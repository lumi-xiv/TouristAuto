using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using TouristAuto.Config;
using TouristAuto.Domain;
using TouristAuto.Routes;

namespace TouristAuto.Game;

/// <summary>
/// Does one vista from start to end: MappingTheRealm does the trip, then the recorded jump puzzle is played (or a few
/// steps lead into the zone where the game accepts the emote, see <see cref="ZonePlacer"/>), the vista emote too, and
/// the game must log it. When MappingTheRealm fails or is missing, the trip goes on without it: teleport (if needed), aethernet through Lifestream (if it saves walking, or if the zone has no main aetheryte),
/// wait for the vnavmesh navmesh, mount, fly or walk (sprint, unstuck by jumps), land. Every step has a timeout; every end of a trip is reported in
/// chat, in the Dalamud log, in the plugin report and through <see cref="Finished"/>. Nothing fails silently.
/// </summary>
public sealed class Navigator : IDisposable
{
    private const float ArrivalDistance = 4f;

    /// <summary>Close enough to use the aethernet (Lifestream accepts 11y; a main aetheryte is wide).</summary>
    private const float ShardReach = 4f;
    private const float MainReach = 9f;

    private const float MountMinDistance = 40f;
    private const float SprintMinDistance = 50f;

    private static readonly TimeSpan TeleportStartTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan TravelTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan NavmeshTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PathfindGrace = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(2);

    /// <summary>Standing still after the walk to a shard; there is no loading screen to recover from.</summary>
    private static readonly TimeSpan ShardSettle = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan ShardWalkBase = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LandTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DismountRetry = TimeSpan.FromSeconds(1);

    /// <summary>Going up and right above the spot takes about a second.</summary>
    private static readonly TimeSpan RiseTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan EmoteDelay = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan SimulatedVerifyDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan VerifyTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Closer than this to the start of a recorded route, the route is played from here (no travel).</summary>
    private const float AtRouteStart = 1f;
    /// <summary>A jump asked right after dismounting is dropped by the game (vista 35, 20/12/2026: 88 ms after).</summary>
    private static readonly TimeSpan ClimbSettle = TimeSpan.FromSeconds(1);

    /// <summary>MappingTheRealm may build the mesh of a new zone first.</summary>
    private static readonly TimeSpan DrivenTimeout = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan TalkTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

    private const string DriverBusy = "MappingTheRealm is already moving you for another plugin or from its own window";

    private readonly IFramework _framework;
    private readonly IClientState _clientState;
    private readonly IObjectTable _objects;
    private readonly ICondition _condition;
    private readonly IChatGui _chat;
    private readonly IPluginLog _log;
    private readonly VnavIpc _vnav;
    private readonly LifestreamIpc _lifestream;
    private readonly AetheryteLocator _aetherytes;
    private readonly PlayerProgress _progress;
    private readonly UserPositions _positions;
    private readonly PluginConfig _config;
    private readonly ReportLog _report;
    private readonly WalkableFinder _walkable;
    private readonly UnstuckTracker _unstuck = UnstuckTracker.CreateDefault();
    private readonly MountAttempts _mountAttempts = MountAttempts.CreateDefault();
    private readonly LandingAttempts _landing = new();
    private readonly RouteRunner _runner;
    private readonly VistaRoutes _routes;
    private readonly TryCounter _tries;
    private readonly MappingTheRealmIpc _mapping;
    private readonly RouteResumer _resumer;
    private readonly ZonePlacer _placer;
    private readonly Posture _posture;
    private readonly LandingFinder _landings;
    private readonly RetryBudget _retries = new();

    private Step _step = Step.Idle;
    private Step _pausedNext;
    private Vista? _vista;
    private TravelRoute? _route;
    private bool _teleportLoaded;

    /// <summary>The aetheryte or shard to walk to before the aethernet, and how close to get.</summary>
    private Vector3 _shardPosition;
    private float _shardReach;
    private Vector3 _destination;
    private bool _fly;
    private bool _replay;
    private TripRules? _rules;

    /// <summary>When the vista opens, looked for once the player waits there.</summary>
    private DateTimeOffset? _opening;
    private bool _sprinted;
    private bool _pathRunning;
    private string? _spotProblem;
    private string? _emoteProblem;

    /// <summary>From the feet to the nearest side of the zone when the emote was played, negative outside.</summary>
    private float? _emoteMargin;

    /// <summary>No place of the zone can be stood on from where the trip ended.</summary>
    private bool _noGround;

    /// <summary>Where the trip goes first when it is on its own: a position given for the vista, out of its zone.</summary>
    private Vector3? _approach;
    private string _emotePosition = string.Empty;
    private DateTime _moveStarted;
    private TimeSpan _travelBudget;
    private DateTime _tripStarted;
    private DateTime _stepStarted;
    private DateTime _lastDismount;

    /// <summary>Going up to land again, until then at the latest.</summary>
    private DateTime? _riseUntil;
    private string _lastDismountInfo = "none";
    private string _lastMountInfo = "none";
    private bool _climbed;
    private bool _climbStarted;
    /// <summary>The route to replay: the lead (puzzles done before, see "after") then the vista's own route.</summary>
    private IReadOnlyList<RoutePoint>? _climbRoute;

    /// <summary>The routes <see cref="_climbRoute"/> is made of: each one counts its own tries.</summary>
    private IReadOnlyList<RoutePart> _climbParts = [];
    private bool _triesCounted;

    /// <summary>Index of the point the jump route is played from: 0, or where it goes on after a fall.</summary>
    private int _climbFrom;

    /// <summary>What went wrong in the jump puzzle so far, one per retry ("fell after point 14").</summary>
    private readonly List<string> _setbacks = [];

    /// <summary>The way back after a fall was told to the player.</summary>
    private bool _wayBackTold;

    /// <summary>MappingTheRealm does this trip; false once it failed.</summary>
    private bool _driven;
    private DriverGoal _drivenGoal;
    private Task? _drive;

    /// <summary>Set while MappingTheRealm goes to a place near the vista to land there, before the walk to it.</summary>
    private LandingPlace? _landingPlace;

    /// <summary>Whether a mount can land at the goal is known, or no longer matters: asked once per trip.</summary>
    private bool _landingKnown;

    /// <summary>The flights to the vista took too long to compute: worth one more trip if the first one fails.</summary>
    private bool _flightUnknown;

    /// <summary>Other places to land near the vista, when the mount hangs above the first one.</summary>
    private readonly Queue<LandingPlace> _otherLandings = new();

    /// <summary>They were looked for already: once per trip.</summary>
    private bool _landingsSearched;

    /// <summary>Near the vista: its trip starts again on foot.</summary>
    private bool _walkThere;
    private readonly WalkOffWatch _walkOff = new();

    /// <summary>Why the first landing was no use, reported when there is no other.</summary>
    private string? _landingFailure;

    public Navigator(IFramework framework, IClientState clientState, IObjectTable objects, ICondition condition, IChatGui chat,
        IPluginLog log, VnavIpc vnav, LifestreamIpc lifestream, AetheryteLocator aetherytes, PlayerProgress progress,
        UserPositions positions, PluginConfig config, ReportLog report, WalkableFinder walkable, RouteRunner runner, VistaRoutes routes, TryCounter tries,
        MappingTheRealmIpc mapping, RouteResumer resumer, ZonePlacer placer, Posture posture)
    {
        _framework = framework;
        _clientState = clientState;
        _objects = objects;
        _condition = condition;
        _chat = chat;
        _log = log;
        _vnav = vnav;
        _lifestream = lifestream;
        _aetherytes = aetherytes;
        _progress = progress;
        _positions = positions;
        _config = config;
        _report = report;
        _walkable = walkable;
        _runner = runner;
        _routes = routes;
        _tries = tries;
        _mapping = mapping;
        _resumer = resumer;
        _placer = placer;
        _posture = posture;
        _landings = new LandingFinder(mapping, log);
        _runner.Warning += message =>
        {
            if (_vista is { } vista)
            {
                Warn(vista, message);
            }
        };
        _framework.Update += OnUpdate;
    }

    private enum Step
    {
        Idle,

        /// <summary>Getting up from a chair or the ground: the game does not teleport a seated player.</summary>
        StandingUp,

        /// <summary>A conversation is open: nothing can start.</summary>
        Talking,
        StartShardWalk,
        ShardWalk,
        StartTeleport,
        Teleporting,
        AethernetPending,
        AethernetRunning,
        WaitingNavmesh,
        Mounting,
        StartMove,
        Moving,
        Driven,

        /// <summary>No mount can land at the vista: looking for a place near it.</summary>
        FindingLanding,
        Landing,
        Climbing,
        Resuming,

        /// <summary>A few steps to stand in the zone of the vista.</summary>
        Placing,
        Emoting,
        Verifying,
        Paused,
    }

    /// <summary>Raised exactly once per <see cref="Go"/>, whatever the outcome.</summary>
    public event Action<TourResult>? Finished;

    /// <summary>The recorded route was played from its first point to its last without a failure during this trip.</summary>
    public bool RoutePlayedThrough { get; private set; }

    /// <summary>Raised at the start of each <see cref="Go"/>, before anything moves (a route replay on the bench stops).</summary>
    public event Action? TripStarting;

    public bool IsActive => _step != Step.Idle;
    public bool IsPaused => _step == Step.Paused;
    public string? PausedBefore => IsPaused ? Label(_pausedNext) : null;
    public Vista? Target => _vista;
    public string? Status { get; private set; }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        if (IsActive)
        {
            _vnav.Stop();
            _runner.Stop(); // puts back the settings of vnavmesh and the walk mode
            _resumer.Stop();
            _placer.Stop();
            StopDriver();
            if (_step is Step.AethernetPending or Step.AethernetRunning)
            {
                _lifestream.Abort();
            }
        }

        _landings.Dispose();
    }

    /// <param name="rules">Set by a tour; null for a trip on its own.</param>
    public void Go(Vista vista, TripRules? rules = null)
    {
        TripStarting?.Invoke();
        if (IsActive)
        {
            End(TourOutcome.Stopped, "replaced by another trip");
        }

        // The jump route as it stands now: one recorded or edited in game takes the place of the built-in one.
        vista = _routes.Resolve(vista, out var routeSource);
        _vista = vista;
        _driven = true;
        _drive = null;
        _landingPlace = null;
        _landingKnown = false;
        _flightUnknown = false;
        _landingsSearched = false;
        _walkThere = false;
        _landingFailure = null;
        _otherLandings.Clear();
        _landings.Stop();
        _route = null;
        _tripStarted = DateTime.UtcNow;
        // A vista this character already logged is replayed: success is arriving and playing the emote. A vista
        // ticked "simulated" but never logged by this character (an alt) is a real attempt.
        _replay = _progress.IsLoggedByGame(vista);
        _rules = rules;
        _opening = null;
        _spotProblem = null;
        _lastDismountInfo = "none";
        _landing.Reset();
        _riseUntil = null;
        _emoteProblem = null;
        _emoteMargin = null;
        _emotePosition = string.Empty;
        _noGround = false;
        _approach = null;
        _climbed = false;
        RoutePlayedThrough = false;
        _triesCounted = false;
        _retries.Reset();
        _setbacks.Clear();
        PrepareClimb(vista);
        _log.Info($"#{vista.Number:000}: trip started" + (_replay ? " (replay of a logged vista)" : string.Empty)
                  + (vista.JumpPuzzle?.Route is not null ? routeSource == RouteSource.Local ? ", local route" : ", built-in route" : string.Empty));

        if (Blocked() is { } blocked)
        {
            Interrupt(blocked.Why, blocked.Cause);
            return;
        }

        if (_mapping.IsBusyForOthers())
        {
            // Two plugins would move the player at the same time, whatever the way this trip goes.
            Interrupt(DriverBusy, Interruption.DriverBusy);
            return;
        }

        if (Talking)
        {
            Enter(Step.Talking);
            return;
        }

        if (_posture.IsSeated)
        {
            Enter(Step.StandingUp);
            return;
        }

        Plan(vista);
    }

    /// <summary>A conversation left open stops every trip: 10 vistas failed in a row (#031 and next, 26/12/2026).</summary>
    private void UpdateTalking(Vista vista)
    {
        Status = "Waiting for the end of the conversation...";
        if (!Talking)
        {
            Plan(vista);
        }
        else if (Elapsed > TalkTimeout)
        {
            Fail("the character is still talking to someone, or a question is waiting for an answer: close that window.", unrelated: true);
        }
    }

    private void UpdateStandingUp(Vista vista)
    {
        Status = "Getting up...";
        if (_posture.StandUp())
        {
            Plan(vista);
        }
    }

    /// <summary>The whole jump route of the vista, its lead included (<see cref="Plan"/> drops the lead when the player is
    /// already past it).</summary>
    private void PrepareClimb(Vista vista)
    {
        _climbStarted = false;
        _climbFrom = 0;
        _climbParts = vista.JumpPuzzle is { Route: { } own } puzzle
            ? [.. puzzle.LeadParts ?? [], new RoutePart(VistaRoutes.NameOf(vista), own)]
            : [];
        _climbRoute = _climbParts.Count == 0 ? null : _climbParts.SelectMany(p => p.Points).ToList();
    }

    /// <summary>Chooses the first step from where the player is now.</summary>
    private void Plan(Vista vista)
    {
        if (_clientState.TerritoryType == vista.TerritoryId && _objects.LocalPlayer?.Position is { } here)
        {
            // Already on site (right after a jump puzzle, or the player went there by hand): no travel.
            var point = _positions.TargetFor(vista);
            if (vista.Zone?.Contains(here) == true
                || (SpotCheck.Horizontal(point, here) <= SpotCheck.MaxEmoteDistance && Math.Abs(point.Y - here.Y) <= SpotCheck.MaxClimb))
            {
                _log.Info($"#{vista.Number:000}: already at the vista point");
                _climbed = true;
                Advance(Step.Landing);
                return;
            }

            if (vista.JumpPuzzle?.Route is [var first, ..] && Vector3.Distance(here, first.At) <= AtRouteStart)
            {
                _log.Info($"#{vista.Number:000}: already at the start of its jump route");
                _climbParts = [_climbParts[^1]];
                _climbRoute = _climbParts[0].Points;
                Advance(Step.Landing);
                return;
            }
        }

        var goal = _climbRoute is [var start, ..] ? start.At : _approach ?? _positions.TargetFor(vista);
        if (_driven && vista.JumpPuzzle is not { Route: null }) // a puzzle to do by hand: the usual trip knows where to stop
        {
            StartDriven(vista, _climbRoute is null ? DriverGoal.ForVista(goal, vista.IsArr) : DriverGoal.ForRouteStart(goal));
            return;
        }

        if (_clientState.TerritoryType == vista.TerritoryId)
        {
            Advance(PlanWithinCity(vista, goal));
            return;
        }

        _route = _aetherytes.RouteTo(vista.TerritoryId, goal, Teleporter.IsAttuned, out var reason);
        if (_route is null)
        {
            Fail($"cannot travel to {vista.ZoneName}: {reason}.");
            return;
        }

        Advance(Step.StartTeleport);
    }

    /// <summary>MappingTheRealm does the trip, this plugin the jump puzzle and the emote.</summary>
    private void StartDriven(Vista vista, DriverGoal goal, bool onFoot = false)
    {
        _drivenGoal = goal;
        Enter(Step.Driven);
        // Within a city an NPC is a detour (Kugane, 26/12/2026: up to the airship landing, then down again). Elsewhere it may be
        // the only way in.
        var canFly = _progress.CanFly(vista);
        var withoutWarps = _clientState.TerritoryType == vista.TerritoryId && !canFly;
        _drive = _mapping.Start(vista.TerritoryId, goal.Center, goal.Radius, withoutWarps, withoutPorter: canFly, onFoot, out var error);
        if (_drive is null)
        {
            GoOnWithoutDriver(vista, error ?? "MappingTheRealm refused the trip");
            return;
        }

        _log.Info($"#{vista.Number:000}: MappingTheRealm drives to {goal.Center} in {vista.ZoneName}, within {goal.Radius:0.0}y" + (onFoot ? ", on foot" : withoutWarps ? ", without NPCs" : string.Empty));
    }

    /// <summary>To the very point where a flight gets down, then <see cref="UpdateLanding"/> gets off the mount.</summary>
    private void StartFlight(Vista vista, LandingPlace place)
    {
        _landingPlace = place;
        _landing.Reset();
        _walkOff.Reset();
        Enter(Step.Driven);
        _drive = _mapping.StartExact(vista.TerritoryId, place.Floor, out var error);
        if (_drive is null)
        {
            GoOnWithoutDriver(vista, error ?? "MappingTheRealm refused the trip");
            return;
        }

        _log.Info($"#{vista.Number:000}: MappingTheRealm flies to {place.Floor}{(place.Beside ? string.Empty : ", near the vista")}");
    }

    /// <summary>
    /// Within a radius, MappingTheRealm gives a flight 2.5 s to be computed and leaves the point out when that is too short: it
    /// never thinks of the NPC who opens the way (#162, 26/12/2026: a guard, "Enter the tunnel?"). To a very point it does.
    /// </summary>
    private void StartThroughNpc(Vista vista, string failure)
    {
        var point = _mapping.NearestGround(_drivenGoal.Center, 0.3f, 1f) ?? _drivenGoal.Center;
        Enter(Step.Driven);
        _drive = _mapping.StartExact(vista.TerritoryId, point, out var error);
        if (_drive is null)
        {
            GoOnWithoutDriver(vista, error ?? "MappingTheRealm refused the trip");
            return;
        }

        _log.Info($"#{vista.Number:000}: {failure.TrimEnd('.')}: asking again for the very point {point}, NPCs included");
    }

    /// <summary>
    /// MappingTheRealm flies only to a place where the mount can land, and goes the whole way on the ground otherwise. True
    /// when its trip was stopped to look for such a place near the vista.
    /// </summary>
    private bool LooksForLanding(Vista vista)
    {
        if (_landingKnown || _climbRoute is not null || Loading || _clientState.TerritoryType != vista.TerritoryId
            || _objects.LocalPlayer?.Position is not { } here)
        {
            return false;
        }

        if (!vista.CanMount || !_progress.CanFly(vista))
        {
            _landingKnown = true;
            return false;
        }

        if (_landings.CanReach(_drivenGoal, here, near: Vector3.Distance(here, _drivenGoal.Center) <= MountMinDistance && !_condition[ConditionFlag.InFlight]) is not { } check)
        {
            return false; // not known yet
        }

        _landingKnown = true;
        if (!check.Known)
        {
            _flightUnknown = true;
            return false;
        }

        if (check.OnFoot)
        {
            // Near, MappingTheRealm would still take a mount, and may fail to get off it (#011, 26/12/2026).
            _mapping.Stop();
            _walkThere = true;
            Enter(Step.FindingLanding);
            return true;
        }

        _landingPlace = check.Flight is { } floor ? new LandingPlace(floor, 0, Beside: true) : null;
        if (_landingPlace is null)
        {
            _log.Info($"#{vista.Number:000}: no flight gets down to {_drivenGoal.Center}, looking for a place near it");
        }

        _mapping.Stop();
        Enter(Step.FindingLanding);
        return true;
    }

    private void UpdateFindingLanding(Vista vista)
    {
        Status = $"Looking for a place to land near #{vista.Number:000}...";
        if (_drive is { } stopping)
        {
            // Its own search must be over before the questions start.
            if (!stopping.IsCompleted && Elapsed < StopTimeout)
            {
                return;
            }

            _drive = null;
            if (_landingPlace is { } direct)
            {
                StartFlight(vista, direct);
                return;
            }

            if (_walkThere)
            {
                _walkThere = false;
                StartDriven(vista, _drivenGoal, onFoot: true);
                return;
            }

            SearchLandings(vista);
        }

        if (!_landings.Update())
        {
            return;
        }

        foreach (var place in _landings.Found)
        {
            _otherLandings.Enqueue(place);
        }

        if (_otherLandings.TryDequeue(out var first))
        {
            StartFlight(vista, first);
        }
        else if (_landingFailure is { } failure)
        {
            if (_noGround && !_replay)
            {
                Advance(Step.Emoting); // a real attempt still plays the emote
            }
            else
            {
                Fail(failure);
            }
        }
        else if (_landings.NoneLeads)
        {
            // A way on the ground would go through one of them. MappingTheRealm looks for it all the same (#050, 26/12/2026: a minute
            // on a rented chocobo, 723 yalms the wrong way).
            GoOnWithoutDriver(vista, "no place to land around leads to the vista");
        }
        else
        {
            StartDriven(vista, _drivenGoal);
        }
    }

    private void SearchLandings(Vista vista)
    {
        _landingsSearched = true;
        _drivenGoal = DriverGoal.ForVista(_positions.TargetFor(vista), vista.IsArr);
        _landings.Start(_objects.LocalPlayer?.Position ?? _drivenGoal.Center, _drivenGoal.Center, _positions.ApproachFor(vista), vista.Zone, $"#{vista.Number:000}");
    }

    /// <summary>The mount could not land there, or the player is not in the zone: the next place near the vista. False when none
    /// is left.</summary>
    private bool TryAnotherLanding(Vista vista, string failure)
    {
        if (!_driven || _climbRoute is not null || !vista.CanMount || !_progress.CanFly(vista))
        {
            return false;
        }

        _landingPlace = null;
        if (_otherLandings.TryDequeue(out var next))
        {
            _log.Info($"#{vista.Number:000}: {failure}, trying another place to land");
            StartFlight(vista, next);
            return true;
        }

        if (_landingsSearched)
        {
            return false;
        }

        _log.Info($"#{vista.Number:000}: {failure}, looking for a place to land near the vista");
        _landingFailure = failure;
        _drive = null;
        SearchLandings(vista);
        Enter(Step.FindingLanding);
        return true;
    }

    /// <summary>On the ground after the flight: now to the vista itself.</summary>
    private void LeaveLandingPlace(Vista vista, LandingPlace place)
    {
        _landingPlace = null;
        _drive = null;
        if (place.Beside)
        {
            StartPlacing(vista);
        }
        else
        {
            _log.Info($"#{vista.Number:000}: landed near the vista, walking to it");
            StartDriven(vista, DriverGoal.ForVista(_positions.TargetFor(vista), vista.IsArr), onFoot: true);
        }
    }

    private void UpdateDriven(Vista vista)
    {
        Status = $"MappingTheRealm is going to #{vista.Number:000} ({Elapsed.TotalSeconds:0} s)...";
        if (LooksForLanding(vista))
        {
            return;
        }

        if (_drive is not { IsCompleted: true } drive)
        {
            if (_landingPlace is { } flight && _objects.LocalPlayer?.Position is { } at
                && _walkOff.Sample(at, flight.Floor, Loading || Talking || _condition[ConditionFlag.Mounted] || _condition[ConditionFlag.Casting]
                                                     || _condition[ConditionFlag.MountOrOrnamentTransition]))
            {
                _mapping.Stop();
                GoOnWithoutDriver(vista, "MappingTheRealm walks instead of flying");
                return;
            }

            if (Elapsed > DrivenTimeout)
            {
                Fail($"MappingTheRealm did not arrive in {DrivenTimeout.TotalMinutes:0} minutes.");
            }

            return;
        }

        if (drive.IsCanceled)
        {
            // Stopped from its own window, or by a trip that replaced this one: not a reason to walk off again.
            Fail("the trip was stopped in MappingTheRealm.", unrelated: true);
            return;
        }

        if (Loading)
        {
            return;
        }

        if (drive.Exception?.GetBaseException() is { } failure)
        {
            if (MappingTheRealmIpc.IsBusyError(failure))
            {
                Interrupt(DriverBusy, Interruption.DriverBusy);
                return;
            }

            if (_flightUnknown && _landingPlace is null && !Talking && _clientState.TerritoryType == vista.TerritoryId)
            {
                _flightUnknown = false;
                StartThroughNpc(vista, failure.Message);
                return;
            }

            GoOnWithoutDriver(vista, $"MappingTheRealm could not get there ({failure.Message.TrimEnd('.')})");
            return;
        }

        var here = _objects.LocalPlayer?.Position ?? default;
        if (_clientState.TerritoryType != vista.TerritoryId)
        {
            Fail($"MappingTheRealm arrived in the wrong zone (expected {vista.ZoneName}).");
            return;
        }

        var goal = _landingPlace?.Floor ?? _drivenGoal.Center;
        _log.Info($"#{vista.Number:000}: MappingTheRealm arrived in {Elapsed.TotalSeconds:0.0} s, at {here}, {SpotCheck.Horizontal(goal, here):0.00}y from the goal on the ground plane, height {here.Y - goal.Y:+0.00;-0.00;0.00}y");
        _drive = null;
        Advance(Step.Landing);
    }

    /// <summary>The safety net: the usual trip takes over from where the player was left.</summary>
    private void GoOnWithoutDriver(Vista vista, string reason)
    {
        Warn(vista, $"{reason.TrimEnd('.')}: going on without it.");
        _log.Info($"#{vista.Number:000}: taking over at {_objects.LocalPlayer?.Position} in zone {_clientState.TerritoryType}, mounted {_condition[ConditionFlag.Mounted]}, in flight {_condition[ConditionFlag.InFlight]}");
        _driven = false;
        _drive = null;
        _landingPlace = null;
        if (_climbRoute is null && _positions.ApproachFor(vista) is { } approach)
        {
            _approach = approach;
            _log.Info($"#{vista.Number:000}: first to {approach}, near the vista (out of its zone: {vista.Zone?.Problem(approach)})");
        }

        Plan(vista);
    }

    /// <summary>Stops the trip of MappingTheRealm, only when this plugin asked for one that still runs.</summary>
    private void StopDriver()
    {
        if (_drive is { IsCompleted: false })
        {
            _mapping.Stop();
        }

        _drive = null;
    }

    /// <summary>First step of a trip to a place of the zone the player is already in.</summary>
    private Step PlanWithinCity(Vista vista, Vector3 goal)
    {
        if (_objects.LocalPlayer?.Position is not { } here || _progress.CanFly(vista))
        {
            return Step.WaitingNavmesh;
        }

        var inSight = _vnav.IsReady()
            ? _objects.Where(o => o.ObjectKind == ObjectKind.Aetheryte && o.IsTargetable).Select(o => o.Position).ToList()
            : [];
        if (_aetherytes.TripWithin(vista.TerritoryId, here, goal, Teleporter.IsAttuned, inSight, _lifestream.IsAvailable(), out var shard) is not { } trip)
        {
            return Step.WaitingNavmesh;
        }

        var onFoot = AethernetChoice.Walk(new Vector2(here.X, here.Z), new Vector2(goal.X, goal.Z));
        var how = trip.IsWalk ? "on foot"
            : trip.From is { } start ? $"aethernet from {start.Name} to {trip.To!.Name}"
            : trip.To is { } to ? $"teleport, then aethernet to {to.Name}"
            : "teleport";
        _log.Info($"#{vista.Number:000}: already in the city, fastest is {how}: about {trip.Seconds:0} s ({onFoot:0} s on foot, {inSight.Count} aetheryte(s) in sight)");
        if (trip.IsWalk)
        {
            return Step.WaitingNavmesh;
        }

        _route = new TravelRoute(trip.Teleport, trip.To, ShardOptional: true, TeleportOptional: true);
        _shardPosition = shard ?? default;
        _shardReach = trip.From is { IsMain: true } ? MainReach : ShardReach;
        return trip.Teleport is null ? Step.StartShardWalk : Step.StartTeleport;
    }

    public void Stop()
    {
        if (IsActive)
        {
            _chat.Print($"Travel to #{_vista?.Number:000} stopped.", "TouristAuto");
            End(TourOutcome.Stopped, "stopped by the player");
        }

        _vnav.Stop();
    }

    public void Continue()
    {
        if (IsPaused)
        {
            Enter(_pausedNext);
        }
    }

    private bool Loading => _condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51] || _objects.LocalPlayer is null;

    /// <summary>In a conversation, or answering a question (the fare of a ferryman).</summary>
    private bool Talking => _condition[ConditionFlag.OccupiedInEvent] || _condition[ConditionFlag.OccupiedInQuestEvent] || _condition[ConditionFlag.Occupied];

    private TimeSpan Elapsed => DateTime.UtcNow - _stepStarted;

    private static TimeSpan Clock => TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>What keeps the player from travelling right now, or null.</summary>
    public (string Why, Interruption Cause)? Blocked() =>
        !_clientState.IsLoggedIn ? ("logged out", Interruption.LoggedOut)
        : _condition[ConditionFlag.Unconscious] ? ("knocked out", Interruption.KnockedOut)
        : _condition[ConditionFlag.InCombat] ? ("in combat", Interruption.Combat)
        : _condition[ConditionFlag.BoundByDuty] ? ("in a duty", Interruption.Duty)
        : _condition[ConditionFlag.WatchingCutscene] || _condition[ConditionFlag.OccupiedInCutSceneEvent] ? ("in a cutscene", Interruption.Cutscene)
        : null;

    private void Enter(Step step)
    {
        _step = step;
        _stepStarted = DateTime.UtcNow;
    }

    /// <summary>Moves to the next step, or pauses before it in step-by-step mode.</summary>
    private void Advance(Step next)
    {
        if (!_config.StepMode)
        {
            Enter(next);
            return;
        }

        _pausedNext = next;
        Enter(Step.Paused);
        Status = $"Paused before: {Label(next)}. Press Continue.";
        _log.Info($"#{_vista?.Number:000}: paused before {Label(next)}");
    }

    private string Label(Step step) => step switch
    {
        Step.StandingUp => "getting up",
        Step.Talking => "conversation",
        Step.StartTeleport or Step.Teleporting => "teleport",
        Step.StartShardWalk or Step.ShardWalk or Step.AethernetPending or Step.AethernetRunning => "aethernet",
        Step.WaitingNavmesh => "navmesh",
        Step.Mounting => "mount",
        Step.StartMove or Step.Moving => "travel",
        Step.Driven => "MappingTheRealm",
        Step.FindingLanding => "place to land",
        Step.Landing => "landing",
        Step.Climbing => RouteNaming.Of(_climbRoute),
        Step.Resuming => $"way back to the {RouteNaming.Of(_climbRoute)}",
        Step.Placing => "steps to the zone",
        Step.Emoting => "emote",
        Step.Verifying => "check",
        _ => step.ToString(),
    };

    private void OnUpdate(IFramework framework)
    {
        if (_step == Step.Idle || _vista is not { } vista)
        {
            return;
        }

        try
        {
            if (Blocked() is { } blocked)
            {
                Interrupt(blocked.Why, blocked.Cause);
                return;
            }

            switch (_step)
            {
                case Step.StandingUp:
                    UpdateStandingUp(vista);
                    break;
                case Step.Talking:
                    UpdateTalking(vista);
                    break;
                case Step.StartShardWalk:
                    StartShardWalk(vista);
                    break;
                case Step.ShardWalk:
                    UpdateShardWalk(vista);
                    break;
                case Step.StartTeleport:
                    StartTeleport(vista);
                    break;
                case Step.Teleporting:
                    UpdateTeleporting();
                    break;
                case Step.AethernetPending:
                    UpdateAethernetPending();
                    break;
                case Step.AethernetRunning:
                    UpdateAethernetRunning(vista);
                    break;
                case Step.WaitingNavmesh:
                    UpdateWaitingNavmesh(vista);
                    break;
                case Step.Mounting:
                    UpdateMounting(vista);
                    break;
                case Step.StartMove:
                    StartMoving(vista);
                    break;
                case Step.Moving:
                    UpdateMoving(vista);
                    break;
                case Step.Driven:
                    UpdateDriven(vista);
                    break;
                case Step.FindingLanding:
                    UpdateFindingLanding(vista);
                    break;
                case Step.Landing:
                    UpdateLanding(vista);
                    break;
                case Step.Climbing:
                    UpdateClimbing(vista);
                    break;
                case Step.Resuming:
                    UpdateResuming(vista);
                    break;
                case Step.Placing:
                    UpdatePlacing(vista);
                    break;
                case Step.Emoting:
                    UpdateEmoting(vista);
                    break;
                case Step.Verifying:
                    UpdateVerifying(vista);
                    break;
            }
        }
        catch (Exception e)
        {
            _log.Error(e, "Navigator step failed");
            _report.Add(ReportLevel.Error, "Navigator", $"#{vista.Number:000}: exception in {Label(_step)}: {e.Message}", DateTimeOffset.Now);
            Fail($"unexpected error ({e.Message}).");
        }
    }

    private void StartShardWalk(Vista vista)
    {
        if (AtShard())
        {
            Enter(Step.AethernetPending);
            return;
        }

        if (_walkable.Find(vista, _shardPosition) is not { } floor || !_vnav.MoveTo(floor, false))
        {
            WalkInstead(vista, "no way to the aetheryte");
            return;
        }

        var from = _objects.LocalPlayer?.Position ?? floor;
        _travelBudget = ShardWalkBase + TimeSpan.FromSeconds(0.5 * Vector3.Distance(from, floor));
        _log.Info($"#{vista.Number:000}: walking to the aetheryte at {_shardPosition}, {Vector3.Distance(from, _shardPosition):0}y away");
        Enter(Step.ShardWalk);
    }

    private void UpdateShardWalk(Vista vista)
    {
        Status = "Walking to the aetheryte...";
        if (AtShard())
        {
            _vnav.Stop();
            Enter(Step.AethernetPending);
        }
        else if (Elapsed > _travelBudget || (Elapsed > PathfindGrace && !_vnav.IsBusy()))
        {
            _vnav.Stop();
            WalkInstead(vista, "could not get to the aetheryte");
        }
    }

    private bool AtShard() =>
        _objects.LocalPlayer?.Position is { } here
        && Vector2.Distance(new Vector2(here.X, here.Z), new Vector2(_shardPosition.X, _shardPosition.Z)) <= _shardReach;

    private void WalkInstead(Vista vista, string reason)
    {
        _log.Warning($"#{vista.Number:000}: {reason}, walking to the vista");
        Advance(Step.WaitingNavmesh);
    }

    private void StartTeleport(Vista vista)
    {
        var route = _route!;
        var city = route.Teleport!;
        if (_condition[ConditionFlag.Casting] || _condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.Occupied])
        {
            FailTeleport("cannot teleport right now (casting, loading or busy).");
            return;
        }

        if (!Teleporter.Teleport(city.AetheryteId))
        {
            FailTeleport($"the game refused the teleport to {city.Name}.");
            return;
        }

        _log.Info($"#{vista.Number:000}: teleport to {city.Name}" + (route.Shard is { } s ? $", then aethernet to {s.Name}" : string.Empty));
        _teleportLoaded = false;
        Enter(Step.Teleporting);
    }

    private void UpdateTeleporting()
    {
        var route = _route!;
        var city = route.Teleport!;
        Status = $"Teleporting to {city.Name}...";
        _teleportLoaded |= Loading;

        if (_clientState.TerritoryType == city.TerritoryId && !Loading && (!route.TeleportOptional || TeleportArrived(city)))
        {
            Advance(route.Shard is null ? Step.WaitingNavmesh : Step.AethernetPending);
            return;
        }

        var casting = _condition[ConditionFlag.Casting];
        if (Elapsed > TeleportStartTimeout && !casting && !Loading)
        {
            FailTeleport("the teleport did not happen (cast interrupted, or not enough gil?).");
        }
        else if (Elapsed > TravelTimeout)
        {
            FailTeleport("the teleport took too long.");
        }
    }

    private bool TeleportArrived(AetheryteSpot city) =>
        _objects.LocalPlayer?.Position is { } here
        && AethernetChoice.HasArrived(Vector2.Distance(new Vector2(here.X, here.Z), city.PositionXz), _teleportLoaded);

    /// <summary>Without the teleport the trip fails, unless the player is already in the zone: then it goes on foot.</summary>
    private void FailTeleport(string reason)
    {
        if (_route is not { TeleportOptional: true })
        {
            Fail(reason, unrelated: true);
            return;
        }

        _log.Warning($"#{_vista?.Number:000}: {reason} Walking.");
        Advance(Step.WaitingNavmesh);
    }

    private void UpdateAethernetPending()
    {
        var shard = _route!.Shard!;
        Status = $"Taking the aethernet to {shard.Name}...";
        if (Elapsed < (_route.Teleport is null ? ShardSettle : SettleDelay))
        {
            return;
        }

        if (!_lifestream.AethernetTeleport(shard.AetheryteId))
        {
            if (_route.ShardOptional)
            {
                _log.Info($"#{_vista?.Number:000}: no aethernet to {shard.Name} ({_lifestream.LastError ?? "refused by Lifestream"}), walking");
                Advance(Step.WaitingNavmesh);
                return;
            }

            Fail(_lifestream.LastError ?? $"Lifestream refused the aethernet to {shard.Name}.");
            return;
        }

        Enter(Step.AethernetRunning);
    }

    private void UpdateAethernetRunning(Vista vista)
    {
        var shard = _route!.Shard!;
        Status = $"Taking the aethernet to {shard.Name}...";
        // Within the same zone nothing but Lifestream tells that the trip is under way: leave it time to start.
        var started = !_route.ShardOptional || Elapsed >= SettleDelay;
        if (started && _clientState.TerritoryType == vista.TerritoryId && !Loading && !_lifestream.IsBusy())
        {
            var here = _objects.LocalPlayer!.Position;
            _log.Info($"#{vista.Number:000}: aethernet done, {Vector2.Distance(new Vector2(here.X, here.Z), shard.PositionXz):0}y from {shard.Name}");
            Advance(Step.WaitingNavmesh);
        }
        else if (Elapsed > TravelTimeout)
        {
            if (_route.ShardOptional)
            {
                _lifestream.Abort();
                _log.Warning($"#{vista.Number:000}: the aethernet to {shard.Name} took too long, walking");
                Advance(Step.WaitingNavmesh);
                return;
            }

            Fail("the aethernet trip took too long (see Lifestream's messages).");
        }
    }

    private void UpdateWaitingNavmesh(Vista vista)
    {
        if (Loading)
        {
            Status = "Loading...";
            return;
        }

        if (_clientState.TerritoryType != vista.TerritoryId)
        {
            Fail($"arrived in the wrong zone (expected {vista.ZoneName}).");
            return;
        }

        if (!_vnav.IsReady())
        {
            var progress = _vnav.BuildProgress();
            Status = progress >= 0 ? $"vnavmesh is building the navmesh ({progress:P0})..." : "Waiting for vnavmesh...";
            if (_vnav.LastError is { } error)
            {
                Fail(error);
            }
            else if (Elapsed > NavmeshTimeout)
            {
                Fail("vnavmesh did not get ready in 5 minutes.");
            }

            return;
        }

        _mountAttempts.Reset();
        _lastMountInfo = "none";
        Advance(Step.Mounting);
    }

    private void UpdateMounting(Vista vista)
    {
        var canFly = _progress.CanFly(vista);
        var player = _objects.LocalPlayer?.Position;
        var distance = player is { } p ? Vector3.Distance(p, _approach ?? _positions.TargetFor(vista)) : 0f;
        var mounted = _condition[ConditionFlag.Mounted];
        var wanted = vista.CanMount && (canFly || distance > MountMinDistance);

        if (mounted || !wanted)
        {
            Advance(Step.StartMove);
            return;
        }

        Status = "Mounting...";
        var ready = _objects.LocalPlayer is { IsTargetable: true };
        var busy = _condition[ConditionFlag.Casting] || _condition[ConditionFlag.MountOrOrnamentTransition];
        switch (_mountAttempts.Next(Elapsed, ready, busy))
        {
            case MountAction.Wait:
                return;
            case MountAction.Request:
                RequestMount(vista, canFly);
                return;
        }

        Warn(vista, $"could not mount after {_mountAttempts.Requests} tries, going on foot.");
        _log.Info($"#{vista.Number:000}: last mount request: {_lastMountInfo}; character ready {ready}, casting or mounting {busy}");
        Advance(Step.StartMove);
    }

    private void RequestMount(Vista vista, bool canFly)
    {
        var roulette = canFly ? GameActions.FlyingMountRoulette : GameActions.MountRoulette;
        var status = _config.MountId != 0 ? GameActions.MountStatus(_config.MountId) : GameActions.GeneralStatus(roulette);
        var used = _config.MountId != 0 ? GameActions.UseMount(_config.MountId) : GameActions.UseGeneral(roulette);
        // The status is the game's own reason (0 = possible, else a LogMessage row id).
        _lastMountInfo = $"status {status?.ToString(CultureInfo.InvariantCulture) ?? "?"}, used {used}";
        _log.Info(string.Create(CultureInfo.InvariantCulture,
            $"#{vista.Number:000}: mount request {_mountAttempts.Requests}, {Elapsed.TotalSeconds:0.00}s into the step ({_lastMountInfo})"));
    }

    private void StartMoving(Vista vista)
    {
        _fly = _progress.CanFly(vista) && _condition[ConditionFlag.Mounted];
        var target = _approach ?? _positions.TargetFor(vista);

        if (vista.JumpPuzzle is { } puzzle)
        {
            // vnavmesh cannot jump: aim for the start of the puzzle (first point of a recorded route, else the
            // position saved by the player, else shipped data).
            var start = _climbRoute is [var first, ..] ? first.At : _positions.Get(vista) ?? puzzle.Start;
            if (start is null)
            {
                _chat.Print($"#{vista.Number:000} {vista.Name} is a jump puzzle: automatic travel stops here."
                            + PuzzleHelp(vista), "TouristAuto");
                End(TourOutcome.PuzzleStart, "jump puzzle without a known start, stopped after the teleport");
                return;
            }

            target = start.Value;
        }

        var destination = target;
        if (!_fly)
        {
            if (_walkable.Find(vista, target) is not { } floor)
            {
                Fail(_vnav.LastError ?? $"no walkable ground within {WalkableFinder.MaxSearchRadius:0} yalms of the vista point"
                    + (_progress.CanFly(vista)
                        ? " (mount up to fly there)."
                        : ". Walk there yourself once and use \"Save my position here\"."));
                return;
            }

            _spotProblem = SpotCheck.Problem(target, floor);
            if (_spotProblem is { } problem)
            {
                Warn(vista, $"{problem}. If logging fails, find the spot yourself and use \"Save my position here\".");
            }

            destination = floor;
        }

        if (!_vnav.MoveTo(destination, _fly))
        {
            Fail(_vnav.LastError ?? "vnavmesh refused the destination.");
            return;
        }

        _destination = destination;
        _sprinted = false;
        _pathRunning = false;
        var from = _objects.LocalPlayer?.Position ?? destination;
        _moveStarted = DateTime.UtcNow;
        _travelBudget = TourPolicy.TravelBudget(Vector3.Distance(from, destination));
        _log.Info($"#{vista.Number:000}: {(_fly ? "flying" : "walking")} to {destination}");
        Enter(Step.Moving);
        _unstuck.Reset(from, Clock);
    }

    private static string PuzzleHelp(Vista vista) =>
        (vista.JumpPuzzle?.Guide is { } guide ? $" Guide: {guide}" : string.Empty)
        + (vista.Comment is { } comment ? $" ({comment})" : string.Empty);

    private void UpdateMoving(Vista vista)
    {
        var player = _objects.LocalPlayer?.Position;
        var distance = player is { } p ? Vector3.Distance(p, _destination) : float.NaN;
        Status = $"Going to #{vista.Number:000} ({distance:0}y)...";

        if (DateTime.UtcNow - _moveStarted > _travelBudget)
        {
            Fail($"travel took too long ({_travelBudget.TotalSeconds:0} s), {distance:0}y from the destination.");
            return;
        }

        if (_vnav.IsPathfinding())
        {
            // Computing a path is not being stuck: the player stands still meanwhile (long flights take seconds).
            _pathRunning = false;
            return;
        }

        if (Loading)
        {
            // Diving or surfacing (The Ruby Sea, 20/12/2026) freezes the player for ~2 s: not being stuck either.
            _pathRunning = false;
            return;
        }

        if (_vnav.IsPathRunning())
        {
            if (player is not { } position)
            {
                return;
            }

            if (!_pathRunning)
            {
                _pathRunning = true;
                _unstuck.ResetAttempts(position, Clock);
                return;
            }

            TrySprint(vista, distance);
            Unstick(vista, position, distance);
            return;
        }

        if (Elapsed < PathfindGrace)
        {
            return;
        }

        if (distance <= ArrivalDistance && vista.JumpPuzzle is { Route: null })
        {
            _chat.Print($"Reached the start of the jump puzzle for #{vista.Number:000} {vista.Name}: do it by hand, then use {vista.EmoteCommand ?? "the vista emote"}."
                        + PuzzleHelp(vista), "TouristAuto");
            End(TourOutcome.PuzzleStart, $"reached the jump puzzle start ({distance:0.0}y from {_destination})");
        }
        else if (distance <= ArrivalDistance && _approach is not null)
        {
            _approach = null;
            _log.Info($"#{vista.Number:000}: near the vista ({distance:0.0}y from {_destination}), going on to its zone");
            Enter(Step.StartMove);
        }
        else if (distance <= ArrivalDistance)
        {
            _log.Info($"#{vista.Number:000}: arrived ({distance:0.0}y from {_destination})");
            Advance(Step.Landing);
        }
        else
        {
            Fail($"vnavmesh found no path, stopped {distance:0}y away"
                 + (vista.Comment is { } c ? $". Hint: {c}" : ". The spot may need a corrected position in vistas.jsonc."));
        }
    }

    private void TrySprint(Vista vista, float distance)
    {
        // Never sprint towards a recorded jump route: a jump's length depends on the speed.
        if (_sprinted || _fly || _condition[ConditionFlag.Mounted] || !(distance > SprintMinDistance) || vista.JumpPuzzle?.Route is not null
            || !GameActions.CanUseGeneral(GameActions.Sprint))
        {
            return;
        }

        _sprinted = GameActions.UseGeneral(GameActions.Sprint);
        if (_sprinted)
        {
            _log.Info($"#{vista.Number:000}: sprint");
        }
    }

    /// <summary>
    /// vnavmesh keeps "running" when it walks into an obstacle it cannot cross (it never jumps): jump, then
    /// recompute the path, and give up after a few tries (#168, 20/12/2026: a path through a jump puzzle).
    /// </summary>
    private void Unstick(Vista vista, Vector3 position, float distance)
    {
        switch (_unstuck.Sample(position, Clock))
        {
            case UnstuckAction.Jump:
                _log.Info($"#{vista.Number:000}: no progress, jumping (attempt {_unstuck.Attempts}, jump {_unstuck.TotalJumps})");
                GameActions.UseGeneral(GameActions.Jump);
                break;
            case UnstuckAction.Recalculate:
                _log.Info($"#{vista.Number:000}: no progress, new path (attempt {_unstuck.Attempts})");
                _vnav.Stop();
                if (!_vnav.MoveTo(_destination, _fly))
                {
                    Fail(_vnav.LastError ?? "vnavmesh refused the destination.");
                    return;
                }

                _pathRunning = false;
                Enter(Step.Moving);
                break;
            case UnstuckAction.GiveUp:
                _vnav.Stop();
                Fail($"stuck {distance:0}y from the destination, jumps and new paths did not help"
                     + (vista.Comment is { } c ? $". Hint: {c}" : ". The path may need jumps; save a reachable spot with \"Save my position here\"."));
                break;
        }
    }

    private void UpdateLanding(Vista vista)
    {
        Status = "Landing...";
        if (!_condition[ConditionFlag.InFlight] && !_condition[ConditionFlag.Mounted])
        {
            if (_landingPlace is { } place)
            {
                LeaveLandingPlace(vista, place);
                return;
            }

            if (_climbRoute is not null)
            {
                // Its last point is in the zone. No steps up there: they could end in a fall.
                Advance(_climbed ? Step.Emoting : Step.Climbing);
                return;
            }

            StartPlacing(vista);
            return;
        }

        if (_riseUntil is { } until)
        {
            Status = "Going up to land again...";
            if (DateTime.UtcNow < until && _vnav.IsPathRunning())
            {
                return;
            }

            _vnav.Stop();
            _riseUntil = null;
            Enter(Step.Landing); // the time to land starts again
            return;
        }

        if (Elapsed > LandTimeout)
        {
            if (TryAnotherLanding(vista, $"could not land and dismount (last attempt: {_lastDismountInfo})"))
            {
                return;
            }

            Fail($"could not land and dismount (last attempt: {_lastDismountInfo}).");
            return;
        }

        if (DateTime.UtcNow - _lastDismount >= DismountRetry)
        {
            _lastDismount = DateTime.UtcNow;
            // Diagnostic (#170 Shoal Rock failed to land, cause unknown): what the game says about the action, and
            // how high the ground is below.
            var status = GameActions.GeneralStatus(GameActions.Dismount);
            var used = GameActions.UseGeneral(GameActions.Dismount);
            var position = _objects.LocalPlayer?.Position;
            var floor = position is { } p ? _vnav.PointOnFloor(p, 2f) : null;
            var height = position is { } at && floor is { } ground
                ? string.Create(CultureInfo.InvariantCulture, $"{at.Y - ground.Y:0.0}y above the floor")
                : "no floor found below";
            _lastDismountInfo = $"status {status?.ToString(CultureInfo.InvariantCulture) ?? "?"}, used {used}, "
                                + $"in flight {_condition[ConditionFlag.InFlight]}, mounted {_condition[ConditionFlag.Mounted]}, {height}";
            _log.Info($"#{vista.Number:000}: dismount at {position}: {_lastDismountInfo}");
            if (position is { } here && _landing.IsHanging(here, _condition[ConditionFlag.InFlight]))
            {
                LandAgain(vista, here);
            }
        }
    }

    /// <summary>The mount hangs beside the spot: up, then right above it, then down again.</summary>
    private void LandAgain(Vista vista, Vector3 here)
    {
        var spot = _climbRoute is not null && !_climbed ? _climbRoute[_climbFrom].At : _landingPlace?.Floor ?? _positions.TargetFor(vista);
        if (!_vnav.MoveAlong(LandingAttempts.PathAbove(here, spot), fly: true))
        {
            _log.Warning($"#{vista.Number:000}: hanging beside the spot, and {_vnav.LastError}");
            return;
        }

        _riseUntil = DateTime.UtcNow + RiseTimeout;
        _log.Info($"#{vista.Number:000}: hanging {SpotCheck.Horizontal(spot, here):0.0}y beside {spot}, landing again from above");
    }

    private void StartPlacing(Vista vista)
    {
        if (vista.Zone is not { } zone)
        {
            Advance(Step.Emoting);
            return;
        }

        _placer.Start(zone, $"#{vista.Number:000}");
        Advance(Step.Placing);
    }

    private void UpdatePlacing(Vista vista)
    {
        Status = "Standing in the zone of the vista...";
        var state = _placer.Update();
        if (state == PlaceState.Working)
        {
            return;
        }

        _placer.Stop();
        // Under water there is no ground to look for: only the place counts.
        _noGround = state == PlaceState.NoGround && !_condition[ConditionFlag.Diving] && !_condition[ConditionFlag.Swimming];
        if (_noGround && TryAnotherLanding(vista, NoGround(vista).TrimEnd('.')))
        {
            return;
        }

        if (_replay && _noGround)
        {
            Fail(NoGround(vista), final: !_progress.CanFly(vista));
            return;
        }

        // Outside, a real attempt still plays the emote: it costs nothing, and tells whether the zone is right.
        Advance(Step.Emoting);
    }

    /// <summary>On foot, trying again leads to the same place. Flying, it may land on the other side (#047, 26/12/2026).</summary>
    private string NoGround(Vista vista) =>
        $"no ground to stand on in the zone of the vista from here ({(_objects.LocalPlayer?.Position is { } at ? vista.Zone?.Problem(at) : null) ?? "?"}), "
        + "it needs a jump or a recorded route.";

    /// <summary>
    /// Replays the recorded jump route of the vista with the route runner, once dismounted and settled (a jump asked
    /// right after dismounting is dropped by the game).
    /// </summary>
    private void UpdateClimbing(Vista vista)
    {
        if (!_climbStarted)
        {
            if (Elapsed < ClimbSettle || _condition[ConditionFlag.Mounted] || _objects.LocalPlayer is null)
            {
                Status = $"Settling before the {RouteNaming.Of(_climbRoute)}...";
                return;
            }

            _runner.Start(_climbRoute!, _climbFrom, $"#{vista.Number:000}");
            _climbStarted = true;
        }

        var state = _runner.Update();
        Status = _runner.Status ?? Status;
        switch (state)
        {
            case RunnerState.Done:
                CountTries(vista);
                _climbed = true;
                RoutePlayedThrough = _climbFrom == 0 && _setbacks.Count == 0;
                Advance(Step.Emoting);
                return;
            case RunnerState.Failed:
                CountTries(vista);
                if (!TryAgain(vista))
                {
                    Fail(_runner.FailReason ?? "the route replay failed.", unrelated: _runner.End == RouteEnd.NotCounted);
                }

                return;
        }
    }

    /// <summary>
    /// The jump puzzle failed: goes back to a point of its route, or to its start. False when the trip ends there: turned
    /// off, no retry left, or a cause that trying again would not change.
    /// </summary>
    private bool TryAgain(Vista vista)
    {
        if (!_config.ResumePuzzles || _runner.End != RouteEnd.Failed || _clientState.TerritoryType != vista.TerritoryId
            || _condition[ConditionFlag.Unconscious])
        {
            return false;
        }

        var route = _climbRoute!;
        var reached = _runner.Reached;
        var plan = _retries.Next(RouteResume.LastTakeoff(route, reached));
        if (plan == RetryPlan.GiveUp)
        {
            _log.Info($"#{vista.Number:000}: {_retries.Used} retries used, giving up");
            return false;
        }

        if (_mapping.IsBusyForOthers())
        {
            Interrupt(DriverBusy, Interruption.DriverBusy);
            return true;
        }

        _setbacks.Add($"{(_runner.Fell ? "fell" : "stuck")} after point {reached}");
        _log.Info($"#{vista.Number:000}: {_runner.FailReason}");
        _log.Info($"#{vista.Number:000}: retry {_retries.Used}/{_retries.Max}, "
                  + (plan == RetryPlan.FromStart ? "second failure at this jump: from the start" : "looking for a point to go on from"));
        _runner.Stop();
        _wayBackTold = false;
        // From the start: the resumer only waits for the player to stand still, then says that no point is left.
        _resumer.Start(route, plan == RetryPlan.FromStart ? 0 : reached, $"#{vista.Number:000}");
        Advance(Step.Resuming);
        return true;
    }

    private void UpdateResuming(Vista vista)
    {
        if (_clientState.TerritoryType != vista.TerritoryId)
        {
            Fail($"left {vista.ZoneName} after the fall.");
            return;
        }

        if (_condition[ConditionFlag.Unconscious])
        {
            Fail($"knocked out during the {RouteNaming.Of(_climbRoute)}.", unrelated: true);
            return;
        }

        switch (_resumer.Update())
        {
            case ResumeState.Walking:
                TellWayBack(vista, $"point {_resumer.Point + 1}");
                return;
            case ResumeState.Ready:
                TellWayBack(vista, $"point {_resumer.Point + 1}");
                _climbFrom = _resumer.Point;
                _climbStarted = false;
                Advance(Step.Climbing);
                return;
            case ResumeState.NotFound:
                _wayBackTold = false; // told again when the walk back to a point failed
                TellWayBack(vista, "the start");
                PrepareClimb(vista);
                Plan(vista);
                return;
            case ResumeState.MovedAway:
                Fail("moved away after the fall.");
                return;
            default:
                Status = $"{RouteNaming.Title(_climbRoute)}: {_setbacks[^1]}, looking for a point to go back to...";
                return;
        }
    }

    private void TellWayBack(Vista vista, string where)
    {
        var message = $"{_setbacks[^1]}/{_climbRoute!.Count}, going back to {where} (retry {_retries.Used}/{_retries.Max})";
        Status = $"{RouteNaming.Title(_climbRoute)}: {message}...";
        if (_wayBackTold)
        {
            return;
        }

        _wayBackTold = true;
        Warn(vista, message + ".");
    }

    /// <summary>Counts what was played of each route, once per trip and before the runner is stopped.</summary>
    private void CountTries(Vista vista)
    {
        if (!_climbStarted || _triesCounted)
        {
            return;
        }

        _triesCounted = true;
        // Another zone: the player left, which looks like a fall.
        _tries.Count(_climbParts, _runner.Reached, _clientState.TerritoryType == vista.TerritoryId ? _runner.End : RouteEnd.NotCounted);
    }

    private void UpdateEmoting(Vista vista)
    {
        Status = "Playing the vista emote...";
        var now = DateTimeOffset.UtcNow;
        if ((!_replay || _rules is { FollowWindow: true }) && !vista.Conditions.IsAvailableAt(now))
        {
            if (_rules is { WaitForOpening: true })
            {
                _opening ??= vista.Conditions.FindWindow(now)?.Start;
                if (_opening is { } opening && opening - now <= TripRules.LongestWait)
                {
                    Status = $"At #{vista.Number:000}, it opens in {DurationFormat.Compact(opening - now)}...";
                    return;
                }
            }

            _chat.Print($"#{vista.Number:000} {vista.Name}: not available right now (time or weather), skipped.", "TouristAuto");
            End(TourOutcome.Skipped, "not available now (time/weather)");
            return;
        }

        if (Elapsed < EmoteDelay || (_opening is { } opened && now < opened + TripRules.AfterOpening))
        {
            return;
        }

        if (vista.EmoteCommand is not { } emote)
        {
            Fail("the game data has no emote for this vista.");
            return;
        }

        // Where the emote is played, for every attempt: real ones check the zone, replays are judged on it.
        var point = _positions.TargetFor(vista);
        if (_objects.LocalPlayer?.Position is { } at)
        {
            if (vista.Zone is { } zone)
            {
                _emoteMargin = zone.Margin(at);
                _emoteProblem = zone.Problem(at) is { } outside ? $"emote played outside the zone of the vista, {outside}" : null;
                _emotePosition = _emoteProblem ?? string.Create(CultureInfo.InvariantCulture, $"in the zone, {zone.Margin(at):0.00}y from its edge");
            }
            else
            {
                _emoteProblem = SpotCheck.EmoteProblem(point, at);
                _emotePosition = string.Create(CultureInfo.InvariantCulture,
                    $"{SpotCheck.Horizontal(point, at):0.0}y from the vista point horizontally, height {at.Y - point.Y:+0.0;-0.0;0.0}y");
            }
        }

        if (!GameActions.SendCommand(emote))
        {
            Fail($"the emote command {emote} could not be sent.");
            return;
        }

        _log.Info($"#{vista.Number:000}: {emote} ({_emotePosition})");
        Enter(Step.Verifying);
    }

    private void UpdateVerifying(Vista vista)
    {
        Status = "Checking the sightseeing log...";
        if (_replay)
        {
            if (Elapsed >= SimulatedVerifyDelay)
            {
                // The game cannot confirm a replay: where the emote was played is the check. Without the zone it is
                // only a guess, reported as such.
                if (_emoteProblem is { } outside && vista.Zone is not null)
                {
                    Fail($"replay: {outside}. The game would not log it from there.");
                    return;
                }

                if (_emoteProblem is { } problem)
                {
                    Warn(vista, $"replay doubtful, {problem}. The game would probably not log it from there.");
                }
                else
                {
                    _chat.Print($"Replay of #{vista.Number:000} {vista.Name} OK: emote played at the vista point (the game does not log it twice).", "TouristAuto");
                }

                End(TourOutcome.SimulatedOk, _emoteProblem ?? _spotProblem);
            }

            return;
        }

        if (_progress.IsLoggedByGame(vista))
        {
            _chat.Print($"#{vista.Number:000} {vista.Name} logged.", "TouristAuto");
            if (_emoteProblem is { } wrong && vista.Zone is not null)
            {
                Warn(vista, $"the game logged it although the plugin found the {wrong}. The zone is wrong here, please report it.");
            }

            End(TourOutcome.Logged, null);
        }
        else if (Elapsed > VerifyTimeout)
        {
            Fail(_noGround ? NoGround(vista)
                : _emoteProblem is { } why ? $"the game did not log the vista ({why})."
                : $"the game did not log the vista (emote played {_emotePosition}; did the emote play?).", final: _noGround && !_progress.CanFly(vista));
        }
    }

    private void Warn(Vista vista, string message)
    {
        _chat.Print($"#{vista.Number:000}: {message}", "TouristAuto");
        _log.Warning($"#{vista.Number:000}: {message}");
        _report.Add(ReportLevel.Warning, "Navigator", $"#{vista.Number:000}: {message}", DateTimeOffset.Now);
    }

    private void Interrupt(string why, Interruption cause)
    {
        _chat.PrintError($"#{_vista?.Number:000}: stopped, {why}.", "TouristAuto");
        End(TourOutcome.Interrupted, why, cause);
    }

    /// <param name="final">Trying again would not change it.</param>
    /// <param name="unrelated">It says nothing about the vista.</param>
    private void Fail(string reason, bool final = false, bool unrelated = false)
    {
        _chat.PrintError($"#{_vista?.Number:000}: {reason}", "TouristAuto");
        End(TourOutcome.Failed, reason, final: final, unrelated: unrelated);
    }

    /// <summary>Single exit of a trip: stops what runs, logs everywhere, raises <see cref="Finished"/>.</summary>
    private void End(TourOutcome outcome, string? reason, Interruption cause = Interruption.None, bool final = false, bool unrelated = false)
    {
        var step = IsPaused ? _pausedNext : _step;
        if (step is Step.StartShardWalk or Step.ShardWalk or Step.Moving or Step.StartMove or Step.WaitingNavmesh or Step.Climbing
            || _riseUntil is not null)
        {
            _vnav.Stop();
        }

        StopDriver();
        _landings.Stop();

        if (_vista is { } played)
        {
            CountTries(played);
        }

        _runner.Stop();
        _resumer.Stop();
        _placer.Stop();

        if (step is Step.AethernetPending or Step.AethernetRunning)
        {
            _lifestream.Abort();
        }

        _step = Step.Idle;
        Status = null;

        if (_vista is not { } vista)
        {
            return;
        }

        var result = new TourResult(vista.Number, vista.Name, outcome, Label(step), DateTime.UtcNow - _tripStarted, reason,
            _setbacks.Count == 0 ? null : _setbacks.ToList(), cause, final, _emoteMargin, unrelated);
        var line = ReportFormatter.Line(result);
        var level = outcome is TourOutcome.Failed or TourOutcome.Interrupted or TourOutcome.Stopped ? ReportLevel.Warning : ReportLevel.Info;
        if (level == ReportLevel.Warning)
        {
            _log.Warning(line);
        }
        else
        {
            _log.Info(line);
        }

        _report.Add(level, "Navigator", line, DateTimeOffset.Now);
        Finished?.Invoke(result);
    }
}
