using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace TouristAuto.Routes;

/// <summary>Settings shared by the module's game side.</summary>
public static class RoutesModule
{
    /// <summary>Tag of the module's chat messages (the plugin that hosts it).</summary>
    public const string ChatTag = "TouristAuto";
}

/// <summary>
/// Records a jump route done by hand into the local route store (<see cref="RouteStore"/>), where it takes the place
/// of the built-in route of the same name at once. A jump made sprinting is marked <c>"sprint": true</c> (the replay
/// sprints before it, and cancels Jog and Sprint otherwise): a jump's length depends on the speed. A jump made from
/// standing still is marked <c>"standing": true</c> (the replay stops on its takeoff point first). Failed attempts
/// erase themselves (see <see cref="RouteRecorder"/>).
/// </summary>
public sealed class RouteRecording : IDisposable
{
    /// <summary>A jump is made from standing still when the player stood still this shortly before it (forward and
    /// jump pressed together).</summary>
    private static readonly TimeSpan StandingWindow = TimeSpan.FromMilliseconds(250);

    /// <summary>How long after standing still a jump may come and still be a standing jump or a short run-up (the
    /// distance moved since then tells which, see <see cref="RouteRecorder.RunUpMove"/>).</summary>
    private static readonly TimeSpan RunUpWindow = TimeSpan.FromMilliseconds(500);

    private readonly IFramework _framework;
    private readonly IObjectTable _objects;
    private readonly ICondition _condition;
    private readonly IClientState _clientState;
    private readonly IChatGui _chat;
    private readonly IPluginLog _log;
    private readonly RouteStore _store;
    private readonly Func<string?> _author;
    private readonly Func<string, RouteGoal?> _goalOf;
    private readonly RouteRecorder _recorder = new();

    private Stillness _stillness = new();
    private string? _name;
    private uint _territory;
    private string _label = string.Empty;
    private string _logPrefix = string.Empty;
    private bool _wasJumping;
    private int _rewindsSeen;
    private DateTime _started;

    /// <summary>A recording that ended but is not on the disk yet: the zone was left, or the disk refused it.</summary>
    private Unsaved? _unsaved;

    /// <param name="author">Name to sign recorded routes with ("Lumi"), or null when none is set.</param>
    /// <param name="goalOf">The place a route must reach, by route name: a recording that ends beside it ends on it.</param>
    public RouteRecording(IFramework framework, IObjectTable objects, ICondition condition, IClientState clientState,
        IChatGui chat, IPluginLog log, RouteStore store, Func<string?> author,
        Func<string, RouteGoal?> goalOf)
    {
        _goalOf = goalOf;
        _author = author;
        _framework = framework;
        _objects = objects;
        _condition = condition;
        _clientState = clientState;
        _chat = chat;
        _log = log;
        _store = store;
        _framework.Update += OnUpdate;
    }

    /// <summary>The end message of a recording (route saved), for the host's report.</summary>
    public event Action<string>? Saved;

    public bool IsRecording => _name is not null;

    /// <summary>Name of the route being recorded, or null.</summary>
    public string? Name => _name;

    public uint Territory => _territory;

    /// <summary>The points recorded so far (a failed try erased disappears from it).</summary>
    public IReadOnlyList<RoutePoint> Points => _recorder.Points;

    public void Dispose() => _framework.Update -= OnUpdate;

    /// <param name="name">Route name, see <see cref="RouteStore.PathOf"/>.</param>
    /// <param name="label">How the route is called in chat ("#035 U'Ghamaro Mines").</param>
    /// <param name="logPrefix">Start of every log line ("#035").</param>
    public void Start(string name, uint territory, string label, string logPrefix)
    {
        if (_objects.LocalPlayer is not { } player)
        {
            _chat.PrintError("Log in first.", RoutesModule.ChatTag);
            _log.Info($"{logPrefix}: recording refused, not logged in");
            return;
        }

        if (_clientState.TerritoryType != territory)
        {
            _chat.PrintError($"{label} is in another zone: go there, stand at the foot of the puzzle, then record.", RoutesModule.ChatTag);
            _log.Info($"{logPrefix}: recording refused, in zone {_clientState.TerritoryType} instead of {territory}");
            return;
        }

        if (_unsaved is { } dropped)
        {
            _log.Info($"{_logPrefix}: unsaved recording dropped ({dropped.Route.Points.Count} points), another one starts");
            _unsaved = null;
        }

        _store.PathOf(name); // refuses a bad name now, not at the end of the recording
        _name = name;
        _territory = territory;
        _label = label;
        _logPrefix = logPrefix;
        _wasJumping = false;
        _rewindsSeen = 0;
        _started = DateTime.UtcNow;
        _recorder.Start(player.Position);
        _stillness = new Stillness();
        _chat.Print($"Recording {label}: cancel Jog (right click its icon), run or sprint and jump to the end of the "
                    + "route, then type /tauto record stop (no emote). Missed a jump? Come back the same way: the failed "
                    + "try is erased.", RoutesModule.ChatTag);
        _log.Info($"{logPrefix}: recording started at {player.Position}");
    }

    public void Stop()
    {
        if (_name is null)
        {
            if (_unsaved is not null)
            {
                SaveUnsaved();
                return;
            }

            _chat.PrintError("Nothing is being recorded.", RoutesModule.ChatTag);
            _log.Info("record stop: nothing was being recorded");
            return;
        }

        if (End())
        {
            SaveUnsaved();
        }
    }

    /// <summary>Ends the recording; its route waits in <see cref="_unsaved"/>. False when there is no route to keep.</summary>
    private bool End()
    {
        var name = _name!;
        _name = null;
        if (!_recorder.HasRoute)
        {
            var nothing = $"{_logPrefix}: recording stopped with {_recorder.Points.Count} point ({_recorder.Rewinds} failed tries "
                          + "erased): nothing saved, the current route is kept.";
            _chat.PrintError(nothing, RoutesModule.ChatTag);
            _log.Info(nothing);
            return false;
        }

        var points = _recorder.Points.ToList();
        var ended = points[^1].At;
        if (_goalOf(name) is { } goal && RouteEdit.EndOn(points, goal.At, RouteEdit.SnapReach))
        {
            _log.Info($"{_logPrefix}: last point moved {Horizontal(ended, points[^1].At):0.00}y onto {goal.Label}, {points[^1].At}");
        }

        var route = new Route(name, _territory, points)
        {
            Recorded = new DateTimeOffset(_started, TimeSpan.Zero),
            FailedTriesErased = _recorder.Rewinds,
            Author = _author(),
        };
        var message = $"{_logPrefix}: route recorded, {_recorder.Points.Count} points, {_recorder.Jumps} jumps "
                      + $"({_recorder.Points.Count(p => p.Sprint)} sprinting), {_recorder.Rewinds} failed tries erased, "
                      + $"{(DateTime.UtcNow - _started).TotalSeconds:0} s. Saved to {_store.PathOf(name)}, used from the next replay.";
        _unsaved = new Unsaved(route, message);
        return true;
    }

    private void SaveUnsaved()
    {
        var (route, message) = _unsaved!;
        if (_store.TrySave(route) is { } problem)
        {
            _chat.PrintError($"{_logPrefix}: the route could not be saved ({problem}). It is kept: type /tauto record stop to try again.",
                RoutesModule.ChatTag);
            _log.Warning($"{_logPrefix}: recorded route not saved, {problem}");
            return;
        }

        _unsaved = null;
        _chat.Print(message, RoutesModule.ChatTag);
        _log.Info(message);
        if (route.Author is null)
        {
            _chat.Print("Set your name in Options > Routes to sign your routes.", RoutesModule.ChatTag);
        }

        Saved?.Invoke(message);
    }

    /// <summary>Points of another place must not get into the route: a loading screen or another zone ends the recording.
    /// It is not saved by itself, as it would replace the present route.</summary>
    private void EndAway()
    {
        if (End())
        {
            _chat.PrintError($"{_logPrefix}: you left the place, the recording ended ({_unsaved!.Route.Points.Count} points). Type "
                             + "/tauto record stop to save it, or record again to drop it.", RoutesModule.ChatTag);
            _log.Info($"{_logPrefix}: recording ended by a loading screen or a zone change, not saved yet");
        }
    }

    private void OnUpdate(IFramework framework)
    {
        if (_name is not null && (_clientState.TerritoryType != _territory || _condition[ConditionFlag.BetweenAreas]
                                  || _condition[ConditionFlag.BetweenAreas51]))
        {
            EndAway();
            return;
        }

        if (_name is null || _objects.LocalPlayer is not { } player)
        {
            return;
        }

        var jumping = _condition[ConditionFlag.Jumping];
        var statuses = player.StatusList.Select(s => s.StatusId).ToHashSet();
        var now = DateTime.UtcNow;
        _stillness.Update(now, player.Position);
        var standing = _stillness.StillWithin(now, StandingWindow);
        var stoodOn = _stillness.StoodOn(now, RunUpWindow);
        _recorder.Sample(player.Position, jumping, statuses.Contains(PlayerMoves.SprintStatus), standing, stoodOn,
            PlayerMoves.Walking == true);

        if (_recorder.Rewinds > _rewindsSeen)
        {
            _rewindsSeen = _recorder.Rewinds;
            _chat.Print($"Failed try erased: route rewound to point {_recorder.Points.Count}.", RoutesModule.ChatTag);
            _log.Info($"{_logPrefix}: route rewound to point {_recorder.Points.Count} at {player.Position}");
        }

        if (jumping && !_wasJumping)
        {
            var pace = statuses.Contains(PlayerMoves.SprintStatus) ? "sprint" : statuses.Contains(PlayerMoves.JogStatus) ? "jog" : "run";
            var takeoff = _recorder.Points[^1];
            var kind = takeoff.Standing ? ", from standing still"
                : takeoff.RunUp > 0 ? $", short run-up: {Horizontal(player.Position, takeoff.At):0.00}y from where you stood, set to {takeoff.RunUp:0.00}y"
                : Horizontal(player.Position, takeoff.At) < 0.005f ? ""
                : $", taken {Horizontal(player.Position, takeoff.At):0.00}y back, on the last frame on the ground";
            _log.Info($"{_logPrefix}: recorded jump {_recorder.Jumps} at {takeoff.At} ({pace}{kind})");
            if (pace == "jog")
            {
                // The replay cancels Jog: a jump made at jog speed may then fall short.
                _chat.PrintError("This jump was made at Jog speed, which the replay does not use: cancel Jog (right click "
                                 + "its icon), come back and redo it.", RoutesModule.ChatTag);
            }
        }

        if (!jumping && _wasJumping)
        {
            _log.Info($"{_logPrefix}: landed at {player.Position}");
        }

        _wasJumping = jumping;
    }

    private static float Horizontal(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    private sealed record Unsaved(Route Route, string Message);
}
