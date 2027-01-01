using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;

namespace TouristAuto.Routes;

public enum RunnerState
{
    Idle,
    Preparing,
    Running,
    Done,
    Failed,
}

/// <summary>
/// Replays a recorded jump route: vnavmesh walks through the points leg by leg without pathfinding, and each jump
/// is triggered on reaching its takeoff point (never after a delay). Jumps are replayed at the recorded pace: Jog
/// and Sprint are cancelled first, Sprint is used again before a jump made sprinting. Before a jump after a short
/// run-up, the player stops on the takeoff point, faces the landing, runs the run-up and jumps. Call <see cref="Update"/>
/// every frame from <see cref="Start"/> until it returns <see cref="RunnerState.Done"/> or
/// <see cref="RunnerState.Failed"/>. Moved out of the vista navigator on 21/12/2026, behaviour unchanged.
/// </summary>
public sealed class RouteRunner(IObjectTable objects, ICondition condition, IPluginLog log, VnavPath vnav, FrameLimits limits)
{
    private static readonly TimeSpan PaceWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SprintReadyWait = TimeSpan.FromSeconds(70);
    private static readonly TimeSpan PaceRetry = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ClimbStall = TimeSpan.FromSeconds(6);

    /// <summary>Longest wait for the game to run fast enough for jumps.</summary>
    private static readonly TimeSpan SlowWait = TimeSpan.FromSeconds(60);

    /// <summary>vnavmesh waypoint tolerance while replaying a jump route (precise turns at takeoff points).</summary>
    private const float ClimbTolerance = 0.25f;

    /// <summary>vnavmesh tolerance on the way to the takeoff point of a jump made from standing still.</summary>
    private const float StandingTolerance = 0.1f;

    /// <summary>Distance to a takeoff point that triggers the jump (one or two frames of running).</summary>
    private const float JumpReach = 0.35f;

    /// <summary>Moving less than this for <see cref="BlockedAfter"/> while vnavmesh walks the route: blocked.</summary>
    private const float BlockedMove = 0.05f;
    /// <summary>Vista 35, 20/12/2026 16:35: stopped against the wall of the first jump, 5cm short of the takeoff.</summary>
    private static readonly TimeSpan BlockedAfter = TimeSpan.FromSeconds(0.5);

    private readonly JumpRequest _jump = new();
    private readonly FramePace _framePace = new();
    private DateTime? _frameAt;
    private DateTime? _slowSince;

    /// <summary>Landed: the next leg is to be sent, once the game runs fast enough for its jump.</summary>
    private bool _legPending;
    private DateTime _jumpAskedAt;
    private IReadOnlyList<RoutePoint>? _route;
    private int _from;
    private string _prefix = string.Empty;

    /// <summary>The failure has nothing to do with the route (see <see cref="End"/>).</summary>
    private bool _failedOutside;

    /// <summary>The player moved too far in one frame to have walked, jumped or fallen there.</summary>
    private bool _movedAway;
    private Vector3? _seenAt;
    private DateTime _started;
    private bool _paceWarned;

    /// <summary>Sprint or Jog was on at the start, being cancelled (logged once, and once more when gone).</summary>
    private bool _paceOn;

    /// <summary>Jog came back during the jump puzzle (logged once each time).</summary>
    private bool _jogBack;

    private static string PaceNames(IReadOnlySet<uint> statuses) =>
        string.Join(" and ", new[] { (PlayerMoves.JogStatus, "Jog"), (PlayerMoves.SprintStatus, "Sprint") }
            .Where(p => statuses.Contains(p.Item1)).Select(p => p.Item2));
    private float? _savedTolerance;

    /// <summary>Walk or run as the player had it before the replay changed it, to put back.</summary>
    private bool? _savedWalking;
    private RoutePlayer? _routePlayer;
    private int _lastReached;

    /// <summary>Where the player went up in the air without a jump asked (slid, dropped), until back on the ground.</summary>
    private Vector3? _airborneFrom;

    // Diagnostic of each jump: horizontal speed at takeoff, highest point reached and how far out it was.
    private Vector3 _previousPosition;
    private DateTime _previousAt;

    /// <summary>Where the player was on the update before this one: the last move, for the direction of a takeoff.</summary>
    private Vector3 _moveFrom;

    /// <summary>A move shorter than this between two updates gives no direction (a jump from standing still).</summary>
    private const float MinMoveForDirection = 0.02f;
    private float _speed;
    private Vector3? _takeoffAt;
    private float _apexHeight;
    private float _apexOut;

    private int _closestTakeoff = -1;
    private float _closestFlat;
    private float _closestHeight;
    private float _closestDistance;
    private DateTime _lastReachedAt;
    /// <summary>Index of the last point of the leg vnavmesh is walking (the landing of its jump).</summary>
    private int _legEnd;
    /// <summary>The jump of the leg has started: on landing, the next leg is sent.</summary>
    private bool _awaitingLanding;
    /// <summary>A jump from standing still was asked at this takeoff point: vnavmesh walks on when it starts.</summary>
    private int? _standingTakeoff;
    /// <summary>Where the player stood still before the run-up of the coming jump (for the log).</summary>
    private Vector3? _runUpStop;
    private Vector3 _stillAt;
    private DateTime _stillSince;
    private DateTime _lastPaceAction;

    /// <summary>A warning to show the player (the replay goes on).</summary>
    public event Action<string>? Warning;

    public RunnerState State { get; private set; }
    public bool IsActive => State is RunnerState.Preparing or RunnerState.Running;
    public string? FailReason { get; private set; }
    public string? Status { get; private set; }
    public IReadOnlyList<RoutePoint>? Route => _route;

    /// <summary>The replay failed by a fall; false for the other failures (blocked, jump that did not start...).</summary>
    public bool Fell { get; private set; }

    /// <summary>How the replay ended, for the count of tries. To be read before <see cref="Stop"/>.</summary>
    public RouteEnd End => RouteAttempts.EndOf(State == RunnerState.Done, State == RunnerState.Failed, _failedOutside, _movedAway);

    /// <summary>Number of route points reached so far (the points before the start count as reached).</summary>
    public int Reached => _routePlayer?.Reached ?? _from;

    private TimeSpan Elapsed => DateTime.UtcNow - _started;

    /// <param name="from">Index of the point to start from, the player standing near it (0: the whole route).</param>
    /// <param name="logPrefix">Start of every log line, "#035" for a vista.</param>
    public void Start(IReadOnlyList<RoutePoint> route, int from, string logPrefix)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(from, route.Count);
        if (IsActive)
        {
            Stop();
        }

        _route = route;
        _from = from;
        _prefix = logPrefix;
        _started = DateTime.UtcNow;
        _paceWarned = false;
        _paceOn = false;
        _jogBack = false;
        _routePlayer = null;
        _framePace.Reset();
        _frameAt = null;
        _slowSince = null;
        _legPending = false;
        _failedOutside = false;
        Fell = false;
        _movedAway = false;
        _seenAt = null;
        FailReason = null;
        Status = null;
        State = RunnerState.Preparing;
        limits.Lift();
    }

    public RunnerState Update()
    {
        if (!IsActive || objects.LocalPlayer is not { } player)
        {
            return State;
        }

        var now = DateTime.UtcNow;
        if (_frameAt is { } last)
        {
            _framePace.Add((now - last).TotalMilliseconds);
        }

        _frameAt = now;
        _movedAway |= _seenAt is { } seen && Vector3.Distance(seen, player.Position) > RouteAttempts.TeleportStep;
        _seenAt = player.Position;
        if (State == RunnerState.Preparing)
        {
            Prepare(player);
        }
        else
        {
            Run(player);
        }

        return State;
    }

    /// <summary>Stops vnavmesh if the replay was running and gives vnavmesh its tolerance back.</summary>
    public void Stop()
    {
        if (IsActive)
        {
            vnav.Stop();
        }

        Release();
        State = RunnerState.Idle;
        Status = null;
    }

    private void Prepare(IPlayerCharacter player)
    {
        var route = _route!;
        // Jumps are replayed at the recorded pace: cancel Jog and Sprint first (like a right click on their
        // icon), and make sure Sprint is ready when a jump of the route was made sprinting.
        var statuses = player.StatusList.Select(s => s.StatusId).ToHashSet();
        uint[] pace = [PlayerMoves.SprintStatus, PlayerMoves.JogStatus];
        if (pace.Any(statuses.Contains) && !_paceWarned)
        {
            Status = "Cancelling sprint/jog (jumps are replayed at the recorded pace)...";
            if (!_paceOn)
            {
                _paceOn = true;
                log.Info($"{_prefix}: {PaceNames(statuses)} on before the {RouteNaming.Of(route)}, cancelling it");
            }

            if (Elapsed <= PaceWait)
            {
                if (DateTime.UtcNow - _lastPaceAction >= PaceRetry)
                {
                    _lastPaceAction = DateTime.UtcNow;
                    foreach (var id in pace.Where(statuses.Contains))
                    {
                        PlayerMoves.StatusOff(id);
                    }
                }

                return;
            }

            _paceWarned = true;
            Warning?.Invoke($"sprint or jog could not be cancelled, starting the {RouteNaming.Of(route)} anyway.");
        }
        else if (_paceOn && !pace.Any(statuses.Contains))
        {
            _paceOn = false;
            log.Info($"{_prefix}: sprint/jog cancelled, {Elapsed.TotalSeconds:0.0}s after the start");
        }

        if (route.Skip(_from).Any(p => p.Sprint) && !PlayerMoves.CanUse(PlayerMoves.Sprint))
        {
            Status = "Waiting for Sprint to be ready (a jump of this route needs it)...";
            if (Elapsed <= SprintReadyWait)
            {
                return;
            }

            Warning?.Invoke($"Sprint is still not ready, starting the {RouteNaming.Of(route)} anyway.");
        }

        if (TooSlowForJumps())
        {
            return;
        }

        _savedTolerance = vnav.GetTolerance();
        vnav.SetTolerance(ClimbTolerance);
        _routePlayer = new RoutePlayer(route, reach: JumpReach, start: _from);
        _awaitingLanding = false;
        _airborneFrom = null;
        _closestTakeoff = -1;
        _takeoffAt = null;
        _runUpStop = null;
        _standingTakeoff = null;
        if (!StartLeg(route, _from, player.Position))
        {
            return;
        }

        State = RunnerState.Running;
        _jump.Update(DateTime.UtcNow, jumping: true); // forget any request of a previous replay
        _lastReached = _from;
        _lastReachedAt = DateTime.UtcNow;
        _stillAt = player.Position;
        _stillSince = DateTime.UtcNow;
        log.Info($"{_prefix}: {RouteNaming.Of(route)} started, {route.Count} points, {route.Count(p => p.Jump)} jumps"
                 + $" ({route.Count(p => p.Sprint)} sprinting), {_framePace.FramesPerSecond} fps" + (_from > 0 ? $", from point {_from + 1}" : string.Empty));
    }

    private void Run(IPlayerCharacter player)
    {
        var route = _route!;
        var routePlayer = _routePlayer!;
        var jumping = condition[ConditionFlag.Jumping];
        var now = DateTime.UtcNow;
        var dt = (now - _previousAt).TotalSeconds;
        _speed = dt is > 0 and < 0.2 ? Horizontal(player.Position, _previousPosition) / (float)dt : 0f;
        _moveFrom = _previousPosition;
        _previousPosition = player.Position;
        _previousAt = now;
        if (_awaitingLanding && jumping && _takeoffAt is { } from && player.Position.Y - from.Y > _apexHeight)
        {
            _apexHeight = player.Position.Y - from.Y;
            _apexOut = Horizontal(player.Position, from);
        }

        if (_jump.Pending)
        {
            // The game may refuse or silently drop a jump (animation lock): ask again until it starts.
            switch (_jump.Update(DateTime.UtcNow, jumping))
            {
                case JumpStatus.Failed:
                    Fail($"the jump at point {routePlayer.Reached}/{route.Count} did not start ({player.Position}).");
                    return;
                case JumpStatus.Retry:
                    log.Info($"{_prefix}: jump at point {routePlayer.Reached}/{route.Count} not started, asked again");
                    if (_standingTakeoff is { } again)
                    {
                        // The forward move went without the jump: stop it, then jump and go forward together again.
                        vnav.Stop();
                        StandingJump(player, route, again);
                        return;
                    }

                    PlayerMoves.Use(PlayerMoves.Jump);
                    return;
                case JumpStatus.Waiting:
                    return;
                case JumpStatus.Started:
                    _awaitingLanding = true;
                    _standingTakeoff = null;

                    log.Info($"{_prefix}: took off at {player.Position}, "
                             + $"{Horizontal(player.Position, route[_legEnd - 1].At):0.00}y from the recorded takeoff, "
                             + TakeoffDirection(player, route[_legEnd - 1].At, route[_legEnd].At)
                             + (_runUpStop is { } stop ? $", run-up {Horizontal(player.Position, stop):0.00}y at takeoff (set: {route[_legEnd - 1].RunUp:0.00}y)" : string.Empty)
                             + $", speed {_speed:0.0}y/s, {(now - _jumpAskedAt).TotalMilliseconds:0} ms after the request");
                    _runUpStop = null;
                    _takeoffAt = player.Position;
                    _apexHeight = 0f;
                    _apexOut = 0f;
                    break;
            }
        }

        // In the air without a jump asked: slid down a steep slope or dropped off a ledge. No jump starts from the air,
        // so a takeoff point passed meanwhile is missed (vista 168, 22/12/2026 00:05: down a steep roof, past the
        // takeoff without jumping).
        if (jumping && !_awaitingLanding && !_jump.Pending && _airborneFrom is null)
        {
            _airborneFrom = player.Position;
            log.Info($"{_prefix}: in the air without a jump at {player.Position}, heading for point {routePlayer.Reached + 1}/{route.Count}");
        }
        else if (!jumping && _airborneFrom is { } airborne)
        {
            _airborneFrom = null;
            log.Info($"{_prefix}: back on the ground at {player.Position}, {airborne.Y - player.Position.Y:0.00}y lower, "
                     + $"{Horizontal(player.Position, airborne):0.00}y further, at point {routePlayer.Reached}/{route.Count}");
        }

        if (_awaitingLanding && !jumping)
        {
            var landing = route[_legEnd].At;
            log.Info($"{_prefix}: landed at {player.Position}, {Horizontal(player.Position, landing):0.00}y"
                     + $" from the recorded landing, height {player.Position.Y - landing.Y:+0.00;-0.00}y"
                     + $" (vnavmesh {(vnav.IsRunning() ? "still walking" : "had stopped")})"
                     + (_takeoffAt is not null ? $", highest +{_apexHeight:0.00}y above the takeoff, {_apexOut:0.00}y out" : string.Empty));
            _takeoffAt = null;
            // Landed: vnavmesh stopped at the landing point (end of the leg), the next leg goes to the next takeoff.
            _awaitingLanding = false;
            _legPending = true;
        }

        if (_legPending)
        {
            if (TooSlowForJumps())
            {
                _lastReachedAt = now;
                return;
            }

            _legPending = false;
            if (!StartLeg(route, _legEnd, player.Position, landed: true))
            {
                return;
            }
        }

        SetWalking(RouteLegs.IsWalked(route, routePlayer.Reached) && !routePlayer.RunUpGo, routePlayer.Reached);
        KeepPace(routePlayer, player, jumping);
        if (jumping || Vector3.Distance(player.Position, _stillAt) > BlockedMove)
        {
            _stillAt = player.Position;
            _stillSince = DateTime.UtcNow;
        }

        var blocked = DateTime.UtcNow - _stillSince >= BlockedAfter;
        if (blocked && TooSlowForJumps())
        {
            _lastReachedAt = now; // standing still, before a jump most of the time
            return;
        }

        TrackClosestToTakeoff(route, routePlayer, player.Position, jumping);
        var action = routePlayer.Update(player.Position, jumping, blocked);
        Status = $"{RouteNaming.Title(route)}: point {routePlayer.Reached}/{route.Count}...";
        if (routePlayer.Reached != _lastReached)
        {
            _lastReached = routePlayer.Reached;
            _lastReachedAt = DateTime.UtcNow;
        }

        switch (action)
        {
            case RouteAction.RunUp:
                var takeoff = routePlayer.Reached;
                log.Info($"{_prefix}: stopped on point {takeoff + 1}/{route.Count} ({player.Position}), "
                         + $"{Horizontal(player.Position, route[takeoff].At):0.00}y from it, run-up of {route[takeoff].RunUp:0.00}y to the jump");
                _runUpStop = player.Position;
                SetWalking(false, takeoff); // the point may have been walked to: its jump is run
                // Face the jump before running (the run-up is too short for vnavmesh to turn the player), then run
                // straight to the landing: the route player says when the run-up is done.
                FaceLanding(player, route, takeoff);
                _legEnd = Math.Min(takeoff + 1, route.Count - 1);
                vnav.SetTolerance(ClimbTolerance);
                if (!vnav.MoveAlong(RouteLegs.JumpWaypoints(route, takeoff)))
                {
                    Fail(vnav.LastError ?? "vnavmesh refused the jump route.", outside: true);
                }

                return;
            case RouteAction.Jump:
                var standing = route[routePlayer.Reached - 1].Standing;
                var runUp = route[routePlayer.Reached - 1].RunUp > 0;
                _standingTakeoff = standing ? routePlayer.Reached - 1 : null;
                _jumpAskedAt = DateTime.UtcNow;
                _jump.Ask(_jumpAskedAt);
                SetWalking(false, routePlayer.Reached);
                if (standing)
                {
                    StandingJump(player, route, routePlayer.Reached - 1);
                }
                else
                {
                    PlayerMoves.Use(PlayerMoves.Jump);
                }

                var statusIds = player.StatusList.Select(s => s.StatusId).ToHashSet();
                var pace = statusIds.Contains(PlayerMoves.SprintStatus) ? "sprint"
                    : statusIds.Contains(PlayerMoves.JogStatus) ? "jog" : "run";
                log.Info($"{_prefix}: jump at point {routePlayer.Reached}/{route.Count} ({player.Position}, {pace}"
                         + $"{(standing ? ", from standing still" : runUp ? ", after a short run-up" : blocked ? ", blocked short of the takeoff" : "")})");
                return;
            case RouteAction.Fell:
                if (_closestTakeoff >= 0)
                {
                    log.Info($"{_prefix}: closest to the takeoff of point {_closestTakeoff + 1}/{route.Count} before falling: "
                             + $"{_closestFlat:0.00}y on the ground plane, height {_closestHeight:+0.00;-0.00}y, "
                             + $"{_closestDistance:0.00}y in all (jumps within {JumpReach:0.00}y)");
                }

                Fell = true;
                Fail($"fell during the {RouteNaming.Of(route)} after point {routePlayer.Reached}/{route.Count} ({player.Position}). "
                     + "Try again, or record the route again.");
                return;
            case RouteAction.Done:
                vnav.Stop();
                Release();
                State = RunnerState.Done;
                Status = null;
                log.Info($"{_prefix}: {RouteNaming.Of(route)} done");
                return;
        }

        if (DateTime.UtcNow - _lastReachedAt > ClimbStall)
        {
            Fail($"stuck on the {RouteNaming.Of(route)} at point {routePlayer.Reached}/{route.Count} ({player.Position}).");
        }
    }

    /// <summary>The game runs too slowly for a jump (window in the background): wait, up to <see cref="SlowWait"/>, then
    /// fail on the ground rather than fall. True while waiting, and when it just failed.</summary>
    private bool TooSlowForJumps()
    {
        var now = DateTime.UtcNow;
        if (_framePace.Ready)
        {
            if (_slowSince is { } since)
            {
                _slowSince = null;
                log.Info($"{_prefix}: back to {_framePace.FramesPerSecond} fps after {(now - since).TotalSeconds:0.0}s, going on");
            }

            return false;
        }

        if (!_framePace.Known)
        {
            return true; // the first frames of the replay
        }

        var fps = _framePace.FramesPerSecond;
        if (_slowSince is null)
        {
            _slowSince = now;
            log.Warning($"{_prefix}: {fps} fps, too slow for jumps, waiting");
            Warning?.Invoke($"the game runs at {fps} fps, too slow for jumps: bring its window to the front, with the screen on.");
        }

        Status = $"{RouteNaming.Title(_route)}: waiting, {fps} fps is too slow (screen off, or game window in the background?)...";
        if (now - _slowSince >= SlowWait)
        {
            Fail($"the game runs too slowly for jumps ({fps} fps): keep the screen on and its window in front, or lower the graphics.", outside: true);
        }

        return true;
    }

    /// <summary>Diagnostic: how close the player came to the coming takeoff point, logged on a fall (vista 168,
    /// 22/12/2026 00:08: walked past the takeoff of point 63 down a steep roof without jumping, and not in the air).</summary>
    private void TrackClosestToTakeoff(IReadOnlyList<RoutePoint> route, RoutePlayer routePlayer, Vector3 position, bool jumping)
    {
        var k = routePlayer.Reached;
        if (jumping || k >= route.Count || !route[k].Jump)
        {
            return;
        }

        if (k != _closestTakeoff)
        {
            _closestTakeoff = k;
            _closestFlat = float.MaxValue;
        }

        var flat = Horizontal(position, route[k].At);
        if (flat < _closestFlat)
        {
            _closestFlat = flat;
            _closestHeight = position.Y - route[k].At.Y;
            _closestDistance = Vector3.Distance(position, route[k].At);
        }
    }

    /// <summary>Sends vnavmesh the leg of the route starting at point <paramref name="from"/> (up to the landing of
    /// its jump). False, and the replay failed, when vnavmesh refuses it.</summary>
    /// <param name="landed">The player just landed at <paramref name="position"/>: the points of the leg already passed are
    /// not walked back to.</param>
    private bool StartLeg(IReadOnlyList<RoutePoint> route, int from, Vector3 position, bool landed = false)
    {
        var skipped = 0;
        var stops = true;
        List<Vector3> waypoints;
        if (from == _from && route[from].Jump && route[from].Standing && State == RunnerState.Preparing)
        {
            // Replay started on the takeoff of a jump made from standing still: only step onto it, the jump starts
            // there (a leg up to the landing would walk the player off the edge without jumping).
            _legEnd = from;
            waypoints = [route[from].At];
        }
        else if (RouteLegs.IsRunUpTakeoff(route, from) && _routePlayer?.RunUpGo != true)
        {
            // On the takeoff of a jump after a short run-up (landed on it, or the replay starts there): step onto it
            // and stop; the route player says when the player stands still, then the run-up starts.
            _legEnd = from;
            waypoints = [route[from].At];
        }
        else
        {
            _legEnd = RouteLegs.End(route, from);
            // A leg ending on a jump made from standing still or after a short run-up stops on its takeoff point:
            // closer than the usual tolerance.
            stops = _legEnd > from && ((route[_legEnd].Jump && route[_legEnd].Standing) || RouteLegs.IsRunUpTakeoff(route, _legEnd));
            waypoints = RouteLegs.Waypoints(route, from);
            if (landed)
            {
                var ahead = RouteLegs.WaypointsAfterLanding(route, from, position, JumpReach);
                skipped = waypoints.Count - ahead.Count;
                waypoints = ahead;
            }
        }

        // MappingTheRealm answers for vnavmesh without the tolerance: it would stop too short of the takeoff point.
        var aimedPast = !vnav.SetTolerance(stops ? StandingTolerance : ClimbTolerance) && stops;
        if (aimedPast)
        {
            waypoints = RouteLegs.AimPastStop(waypoints, position, StandingTolerance);
        }

        if (!vnav.MoveAlong(waypoints))
        {
            Fail(vnav.LastError ?? "vnavmesh refused the jump route.", outside: true);
            return false;
        }

        log.Info($"{_prefix}: leg of points {from + 1}-{_legEnd + 1}/{route.Count}"
                 + (skipped > 0 ? $", landed past {skipped} of them (not walked back to)" : string.Empty)
                 + (aimedPast ? ", aimed a little past the stop" : string.Empty));
        return true;
    }

    /// <summary>Walks where the route says so, runs everywhere else: a player left in walk mode would miss every jump.</summary>
    private void SetWalking(bool walk, int reached)
    {
        if (PlayerMoves.Walking is not { } now || now == walk)
        {
            return;
        }

        _savedWalking ??= now;
        PlayerMoves.Walking = walk;
        log.Info($"{_prefix}: {(walk ? "walking" : "running")} from point {reached}/{_route!.Count}");
    }

    /// <summary>
    /// Between jumps: Sprint on when the coming jump was made sprinting, off otherwise; Jog always off (it comes
    /// back by itself in towns). At most one change a second, never in the air.
    /// </summary>
    private void KeepPace(RoutePlayer routePlayer, IPlayerCharacter player, bool jumping)
    {
        if (jumping || DateTime.UtcNow - _lastPaceAction < PaceRetry)
        {
            return;
        }

        var statuses = player.StatusList.Select(s => s.StatusId).ToHashSet();
        var wantSprint = routePlayer.NextTakeoff?.Sprint == true;
        var sprinting = statuses.Contains(PlayerMoves.SprintStatus);
        if (statuses.Contains(PlayerMoves.JogStatus))
        {
            _lastPaceAction = DateTime.UtcNow;
            PlayerMoves.StatusOff(PlayerMoves.JogStatus);
            if (!_jogBack)
            {
                _jogBack = true;
                log.Info($"{_prefix}: Jog came back at point {routePlayer.Reached}/{_route!.Count} ({player.Position}), cancelling it");
            }
        }
        else
        {
            _jogBack = false;
        }

        if (wantSprint && !sprinting && PlayerMoves.CanUse(PlayerMoves.Sprint))
        {
            _lastPaceAction = DateTime.UtcNow;
            PlayerMoves.Use(PlayerMoves.Sprint);
            log.Info($"{_prefix}: sprint for the jump after point {routePlayer.Reached}");
        }
        else if (!wantSprint && sprinting)
        {
            _lastPaceAction = DateTime.UtcNow;
            PlayerMoves.StatusOff(PlayerMoves.SprintStatus);
        }
    }

    /// <summary>
    /// A jump from standing still, as the player does it: facing the landing, jump and forward pressed together. The
    /// speed in the air is set at takeoff: forward sent once the jump had started (until 21/12/2026) gave a drift of
    /// 0.62y instead of 1.08y, short of a 1.8y ledge (vista 9, 21:27:20).
    /// </summary>
    private void StandingJump(IPlayerCharacter player, IReadOnlyList<RoutePoint> route, int takeoff)
    {
        FaceLanding(player, route, takeoff);
        PlayerMoves.Use(PlayerMoves.Jump);
        _legEnd = Math.Min(takeoff + 1, route.Count - 1);
        vnav.SetTolerance(ClimbTolerance);
        if (!vnav.MoveAlong(RouteLegs.JumpWaypoints(route, takeoff)))
        {
            Fail(vnav.LastError ?? "vnavmesh refused the jump route.", outside: true);
        }
    }

    /// <summary>
    /// Diagnostic: which way the jump went. A running jump goes the way the player moves, and the body turns after the
    /// move: the facing alone said up to 155 degrees off on jumps that moved 0 to 3 degrees off and landed (vista 168,
    /// 22/12/2026 03:10-03:11). From standing still there is no move: the facing is the direction.
    /// </summary>
    private string TakeoffDirection(IPlayerCharacter player, Vector3 takeoff, Vector3 landing)
    {
        var facing = JumpFacing.DegreesOff(player.Rotation, takeoff, landing);
        if (Horizontal(player.Position, _moveFrom) < MinMoveForDirection)
        {
            return $"facing {facing:0} degrees off the jump";
        }

        var moving = JumpFacing.DegreesOff(JumpFacing.Heading(_moveFrom, player.Position), takeoff, landing);
        return $"moving {moving:0} degrees off the jump (body facing {facing:0} degrees off)";
    }

    private static void FaceLanding(IPlayerCharacter player, IReadOnlyList<RoutePoint> route, int takeoff)
    {
        if (takeoff + 1 < route.Count)
        {
            PlayerMoves.Face(player, JumpFacing.Heading(route[takeoff].At, route[takeoff + 1].At));
        }
    }

    /// <param name="outside">The cause is not the route: the try does not count.</param>
    private void Fail(string reason, bool outside = false)
    {
        _failedOutside = outside;
        vnav.Stop();
        Release();
        FailReason = reason;
        Status = null;
        State = RunnerState.Failed;
    }

    /// <summary>End of the replay: gives vnavmesh its tolerance and the game its frame limits back.</summary>
    private void Release()
    {
        limits.Restore();
        if (_savedWalking is { } walking)
        {
            PlayerMoves.Walking = walking;
            _savedWalking = null;
        }

        if (_savedTolerance is { } tolerance)
        {
            vnav.SetTolerance(tolerance);
            _savedTolerance = null;
        }
    }

    private static float Horizontal(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
}
