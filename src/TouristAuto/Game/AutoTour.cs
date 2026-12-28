using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using TouristAuto.Config;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// The automatic tour: does every vista it was given, in the order of the <see cref="TourPlanner"/>, waits for their
/// time and weather, gets over fights and failures (<see cref="TourSession"/>), and can go on another day. Nothing is
/// computed while a trip or a jump puzzle runs. The tours done once in a given order ("Run all" of the jump puzzles,
/// the test tour) stay with <see cref="TourRunner"/>.
/// </summary>
public sealed class AutoTour : IDisposable
{
    private const string StoppedByPlayer = "stopped by the player";

    private static readonly TimeSpan PauseBetweenVistas = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Calm = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LongestFight = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ReplanEvery = TimeSpan.FromMinutes(1);

    /// <summary>For a longer wait, the player goes to the aetheryte of the next vista: monsters leave it alone.</summary>
    private static readonly TimeSpan WaitAtAetheryte = TimeSpan.FromMinutes(5);

    private readonly IFramework _framework;
    private readonly IClientState _clientState;
    private readonly IPlayerState _playerState;
    private readonly IObjectTable _objects;
    private readonly ICondition _condition;
    private readonly IChatGui _chat;
    private readonly IPluginLog _log;
    private readonly Navigator _navigator;
    private readonly PlayerProgress _progress;
    private readonly VistaCatalog _catalog;
    private readonly VistaRoutes _routes;
    private readonly AetheryteLocator _aetherytes;
    private readonly UserPositions _positions;
    private readonly PluginConfig _config;
    private readonly Action _saveConfig;
    private readonly ReportLog _report;
    private readonly Action<string> _notify;
    private readonly TripEstimate _trips;
    private readonly Posture _posture;

    private Phase _phase = Phase.Idle;
    private TourSession? _session;
    private TourPlanner _planner;
    private Dictionary<int, TourVista> _vistas = [];
    private string _label = string.Empty;

    /// <summary>Replays logged vistas to check that the plugin can do them, and leaves the tour to go on with alone.</summary>
    private bool _check;
    private int? _travelling;
    private int? _justDone;
    private bool _sameZone;
    private bool _starting;
    private bool _wentToWait;
    private DateTime _nextAt;
    private DateTime _planAt;
    private DateTime _calmSince;
    private DateTime _fightSince;

    public AutoTour(IFramework framework, IClientState clientState, IPlayerState playerState, IObjectTable objects, ICondition condition,
        IChatGui chat, IPluginLog log, Navigator navigator, PlayerProgress progress, VistaCatalog catalog, VistaRoutes routes,
        AetheryteLocator aetherytes, UserPositions positions, PluginConfig config, Action saveConfig, ReportLog report, Action<string> notify, Posture posture)
    {
        _framework = framework;
        _clientState = clientState;
        _playerState = playerState;
        _objects = objects;
        _condition = condition;
        _chat = chat;
        _log = log;
        _navigator = navigator;
        _progress = progress;
        _catalog = catalog;
        _routes = routes;
        _aetherytes = aetherytes;
        _positions = positions;
        _config = config;
        _saveConfig = saveConfig;
        _report = report;
        _notify = notify;
        _posture = posture;
        _trips = new TripEstimate(config.TripTimes, saveConfig);
        _planner = new TourPlanner(_trips);
        _navigator.Finished += OnFinished;
        _navigator.TripStarting += OnTripStarting;
        _framework.Update += OnUpdate;
    }

    private enum Phase
    {
        Idle,
        Choosing,
        Waiting,
        Travelling,

        /// <summary>A fight or a cutscene must end first.</summary>
        Calming,
    }

    /// <summary>Raised when a tour starts.</summary>
    public event Action? Started;

    public bool IsRunning => _phase != Phase.Idle;

    public string Label => _label;

    /// <summary>The running tour, or the last one.</summary>
    public TourSession? Session => _session;

    /// <summary>The vista on the way, or the one waited for.</summary>
    public Vista? Current { get; private set; }

    /// <summary>What should come after <see cref="Current"/>, computed before leaving for it.</summary>
    public TourStep? Next { get; private set; }

    /// <summary>What the tour waits for, if it waits.</summary>
    public TourStep? WaitingFor { get; private set; }

    /// <summary>What the tour is doing, for the windows.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>How the last tour ended.</summary>
    public string? LastEnd { get; private set; }

    public Vista VistaOf(TourVista vista) => _catalog.Vistas.First(v => v.Index == vista.Index);

    /// <summary>What is left of the tour stopped before its end, for this character; empty: nothing to go on with.</summary>
    public IReadOnlyList<Vista> Resumable()
    {
        if (IsRunning || _config.SavedTour is not { } saved || !_progress.IsLoggedIn || saved.CharacterId != _playerState.ContentId)
        {
            return [];
        }

        var indices = saved.Vistas.ToHashSet();
        return _catalog.Vistas.Where(v => indices.Contains(v.Index) && IsToDo(v)).ToList();
    }

    /// <summary>How long that many vistas should take, without their jump puzzles and what fails.</summary>
    public TimeSpan TimeFor(int vistas) => _trips.OfTour(vistas, PauseBetweenVistas);

    /// <summary>Not done and unlocked: what a tour can do.</summary>
    public bool IsToDo(Vista vista) => !_progress.IsComplete(vista) && _progress.IsUnlocked(vista);

    public void Resume() => Start(Resumable(), _config.SavedTour?.Label ?? "tour");

    /// <param name="check">Replays vistas this character already logged, whatever their time and weather, the doubtful ones
    /// first. Those not logged yet are left out: that would be a real attempt.</param>
    public void Start(IReadOnlyList<Vista> vistas, string label, bool check = false)
    {
        if (check)
        {
            vistas = vistas.Where(_progress.IsLoggedByGame).ToList();
        }

        if (IsRunning || _navigator.IsActive || vistas.Count == 0)
        {
            return;
        }

        _label = label;
        _check = check;
        _session = new TourSession(vistas.Select(v => v.Index), check ? CheckOrder.MaxFailuresInARow : TourSession.MaxFailuresInARow);
        _vistas = vistas.ToDictionary(v => v.Index, ForPlanner);
        _planner = new TourPlanner(_trips);
        _travelling = null;
        _justDone = null;
        _wentToWait = false;
        Current = null;
        Next = null;
        LastEnd = null;
        Save();
        Tell($"Tour \"{label}\" started: {vistas.Count} vistas.", ReportLevel.Info);
        Started?.Invoke();
        Choose(TimeSpan.Zero);
    }

    public void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        if (_phase == Phase.Travelling && _navigator.IsActive)
        {
            _navigator.Stop(); // reported as Stopped, which ends the tour in OnFinished
        }

        End(StoppedByPlayer);
    }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        _navigator.TripStarting -= OnTripStarting;
        _navigator.Finished -= OnFinished;
    }

    /// <summary>A simulated vista is replayed at any time, unless the player wants to try the waits with it.</summary>
    private TourVista ForPlanner(Vista vista)
    {
        var puzzle = _routes.Resolve(vista, out _).JumpPuzzle;
        var freeReplay = _check || (_progress.IsLoggedByGame(vista) && !_config.SimulatedFollowWindows);
        return new TourVista(vista.Index, vista.TerritoryId, freeReplay ? VistaConditions.None : vista.Conditions)
        {
            PuzzleTime = puzzle?.Route is { } route ? TripEstimate.OfRoute([.. puzzle.Lead ?? [], .. route]) : TimeSpan.Zero,
            After = puzzle?.After - 1, // a number, not an index
            Priority = _check ? CheckOrder.Of(vista.Zone, _positions.ApproachFor(vista) is not null) : 0,
        };
    }

    private void OnUpdate(IFramework framework)
    {
        if (_phase == Phase.Idle || _session is not { } session)
        {
            return;
        }

        try
        {
            if (_phase == Phase.Travelling)
            {
                if (!_navigator.IsActive && _travelling is { } lost)
                {
                    // The trip ended without a result (should not happen): never wait forever.
                    OnFinished(ResultFor(lost, TourOutcome.Failed, "the trip ended without a result"));
                }

                return;
            }

            if (DateTime.UtcNow < _nextAt)
            {
                return;
            }

            _nextAt = DateTime.UtcNow + TimeSpan.FromSeconds(0.5);
            if (_navigator.Blocked() is { } blocked)
            {
                WaitForCalm(blocked.Why, blocked.Cause);
                return;
            }

            if (_phase == Phase.Calming && !IsCalm())
            {
                return;
            }

            if (_objects.LocalPlayer is null || _condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51]
                || _condition[ConditionFlag.Casting])
            {
                return; // loading, or on the way to the aetheryte to wait there
            }

            if (!_posture.StandUp())
            {
                return; // the emote of the last vista may leave the player seated, and the tour may teleport to wait
            }

            Plan(session);
        }
        catch (Exception e)
        {
            _log.Error(e, "Tour step failed");
            End($"unexpected error ({e.Message})");
        }
    }

    private void Plan(TourSession session)
    {
        var now = DateTimeOffset.UtcNow;
        if (WaitingFor is { } waiting && now < waiting.LeaveAt && DateTime.UtcNow < _planAt)
        {
            return;
        }

        _planAt = DateTime.UtcNow + ReplanEvery;
        DropWhatCannotBeDone(session, now);
        if (session.Remaining.Count == 0)
        {
            End(null);
            return;
        }

        var zone = _clientState.TerritoryType;
        if (_planner.Next(ToDo(session), now, zone, _justDone) is not { } step)
        {
            End("nothing left that can be done");
            return;
        }

        if (step.LeaveAt <= now)
        {
            Go(session, step, zone);
            return;
        }

        Wait(step, now, zone);
    }

    private void DropWhatCannotBeDone(TourSession session, DateTimeOffset now)
    {
        foreach (var index in session.Remaining.ToList())
        {
            var vista = _catalog.Vistas.First(v => v.Index == index);
            if (!_check && _progress.IsComplete(vista))
            {
                _log.Info($"tour: #{vista.Number:000} was logged meanwhile");
                session.Drop(index);
            }
            else if (_planner.NeverOpens(_vistas[index], now))
            {
                GiveUp(session, index, "its time and weather never happen together (wrong data?)");
            }
            else if (PuzzleRun.SkipAfter(_vistas[index].After + 1, session.GaveUp) is { } reason)
            {
                GiveUp(session, index, reason);
            }
        }
    }

    private void GiveUp(TourSession session, int index, string reason)
    {
        var result = ResultFor(index, TourOutcome.Skipped, reason);
        session.GiveUp(index, result);
        _report.Add(ReportLevel.Warning, "Tour", ReportFormatter.Line(result), DateTimeOffset.Now);
        _log.Warning($"tour: gave up, {ReportFormatter.Line(result)}");
        Save();
    }

    private List<TourVista> ToDo(TourSession session, int? without = null) =>
        session.Remaining.Where(i => i != without).Select(i => _vistas[i] with { Rank = session.RankOf(i) }).ToList();

    private void Go(TourSession session, TourStep step, uint zone)
    {
        var index = step.Vista.Index;
        var vista = VistaOf(step.Vista);
        _sameZone = vista.TerritoryId == zone;
        _travelling = index;
        _wentToWait = false;
        WaitingFor = null;
        Current = vista;
        Next = _planner.Next(ToDo(session, without: index), step.ArriveAt, vista.TerritoryId, index);
        Status = $"#{vista.Number:000} {vista.Name}";
        _phase = Phase.Travelling;
        _log.Info($"tour: #{vista.Number:000} next, about {(step.ArriveAt - step.LeaveAt).TotalSeconds:0} s away"
                  + (step.Window is { } window ? $", window {window.Start.ToLocalTime():HH:mm:ss} to {window.End.ToLocalTime():HH:mm:ss}" : string.Empty)
                  + $", {session.Remaining.Count} left");
        _starting = true;
        try
        {
            _navigator.Go(vista, new TripRules(WaitForOpening: true, !_check && _config.SimulatedFollowWindows));
        }
        finally
        {
            _starting = false;
        }
    }

    private void Wait(TourStep step, DateTimeOffset now, uint zone)
    {
        var vista = VistaOf(step.Vista);
        var wait = step.LeaveAt - now;
        var opening = (step.Window?.Start ?? step.LeaveAt).ToLocalTime();
        var opens = $"opens at {opening:HH:mm}" + (opening.Date == now.ToLocalTime().Date ? string.Empty : $" on {opening:dd/MM}");
        if (_config.TourWaitMinutes > 0 && wait > TimeSpan.FromMinutes(_config.TourWaitMinutes))
        {
            End($"nothing opens within {_config.TourWaitMinutes} min; #{vista.Number:000} {vista.Name} {opens}");
            return;
        }

        if (WaitingFor?.Vista.Index != step.Vista.Index)
        {
            _log.Info($"tour: waiting for #{vista.Number:000}, it {opens}, leaving in {DurationFormat.Compact(wait)}");
        }

        _phase = Phase.Waiting;
        WaitingFor = step;
        Current = vista;
        Next = null;
        Status = $"Waiting for #{vista.Number:000} {vista.Name}, it {opens}";
        if (wait > WaitAtAetheryte && !_wentToWait && vista.TerritoryId != zone)
        {
            _wentToWait = true; // once per wait, whatever the game answers
            GoToAetheryte(vista);
        }
    }

    private void GoToAetheryte(Vista vista)
    {
        var route = _aetherytes.RouteTo(vista.TerritoryId, _positions.TargetFor(vista), Teleporter.IsAttuned, out var reason);
        if (route?.Teleport is not { } aetheryte)
        {
            _log.Info($"tour: waiting here, {reason ?? "no aetheryte to teleport to"}");
            return;
        }

        var sent = Teleporter.Teleport(aetheryte.AetheryteId);
        _justDone = null;
        _nextAt = DateTime.UtcNow + PauseBetweenVistas; // the cast starts
        _log.Info($"tour: {(sent ? "going to wait" : "the game refused to go and wait")} at {aetheryte.Name}");
    }

    private void WaitForCalm(string why, Interruption cause)
    {
        if (cause is not (Interruption.Combat or Interruption.Cutscene))
        {
            End(why);
            return;
        }

        var now = DateTime.UtcNow;
        if (_phase != Phase.Calming)
        {
            StartCalming();
        }

        _calmSince = now;
        Status = $"Waiting: {why}";
        if (now - _fightSince > LongestFight)
        {
            End($"still {why} after {LongestFight.TotalMinutes:0} minutes");
        }
    }

    private void StartCalming()
    {
        _phase = Phase.Calming;
        _fightSince = DateTime.UtcNow;
        _calmSince = DateTime.UtcNow;
        WaitingFor = null;
        Current = null;
        Next = null;
    }

    private bool IsCalm()
    {
        if (DateTime.UtcNow - _calmSince < Calm)
        {
            return false;
        }

        _phase = Phase.Choosing;
        return true;
    }

    private void Choose(TimeSpan pause)
    {
        _phase = Phase.Choosing;
        WaitingFor = null;
        Status = "Choosing the next vista...";
        _nextAt = DateTime.UtcNow + pause;
    }

    /// <summary>A trip the tour did not start: the player took over.</summary>
    private void OnTripStarting()
    {
        if (IsRunning && !_starting)
        {
            End("another trip was started");
        }
    }

    private void OnFinished(TourResult result)
    {
        if (_phase != Phase.Travelling || _travelling is not { } index || _session is not { } session)
        {
            return;
        }

        _travelling = null;
        var move = session.Record(index, result, out var why);
        var done = result.Outcome is TourOutcome.Logged or TourOutcome.SimulatedOk;
        _justDone = done ? index : null;
        if (done && _vistas[index] is { PuzzleTime.Ticks: 0, Conditions.IsUnconditional: true })
        {
            // Neither a jump puzzle nor a wait for the opening in it: the plain trip.
            _trips.Learn(_sameZone, result.Duration);
        }

        Save();
        switch (move)
        {
            case TourMove.End:
                End(why);
                break;
            case TourMove.WaitForCalm:
                StartCalming();
                break;
            default:
                Choose(PauseBetweenVistas);
                break;
        }
    }

    private void End(string? why)
    {
        if (!IsRunning || _session is not { } session)
        {
            return;
        }

        _phase = Phase.Idle;
        _travelling = null;
        WaitingFor = null;
        Current = null;
        Next = null;
        Status = string.Empty;
        Save();
        LastEnd = why is null ? "finished" : $"ended: {why}";
        var message = $"Tour \"{_label}\" {LastEnd}. {session.Summary()}.";
        Tell(message, why is null ? ReportLevel.Info : ReportLevel.Warning);
        if (why?.StartsWith(StoppedByPlayer, StringComparison.Ordinal) != true)
        {
            _notify(message);
        }
    }

    private void Tell(string message, ReportLevel level)
    {
        _chat.Print(message, "TouristAuto");
        _report.Add(level, "Tour", message, DateTimeOffset.Now);
        _log.Info(message);
    }

    /// <summary>Keeps what is left, to go on another day. Not for a check: what is left of it is what is not checked yet, and
    /// a real tour to go on with must not be lost.</summary>
    private void Save()
    {
        if (_check)
        {
            return;
        }

        _config.SavedTour = _session is { Remaining.Count: > 0 } session && _clientState.IsLoggedIn
            ? new SavedTour { CharacterId = _playerState.ContentId, Label = _label, Vistas = session.Remaining.ToList() }
            : _session is { Remaining.Count: 0 } ? null : _config.SavedTour;
        _saveConfig();
    }

    private TourResult ResultFor(int index, TourOutcome outcome, string reason)
    {
        var vista = _catalog.Vistas.First(v => v.Index == index);
        return new TourResult(vista.Number, vista.Name, outcome, "start", TimeSpan.Zero, reason);
    }
}
