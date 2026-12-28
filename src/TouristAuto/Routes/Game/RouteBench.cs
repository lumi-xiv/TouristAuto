using System;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace TouristAuto.Routes;

/// <summary>
/// "Replay from here": replays a route from one of its points, the player standing on it, to try a jump again
/// without doing the whole puzzle. Nothing else: no travel, no emote. Refused in another zone, more than
/// <see cref="StartReach"/> from the point, mounted, while the host is busy (trip, tour, recording) or while a replay
/// is already running. Stops with a message when the player changes zone or is moved away (teleport).
/// </summary>
public sealed class RouteBench : IDisposable
{
    /// <summary>The player must stand this close to the point the replay starts from (yalms).</summary>
    public const float StartReach = 1f;

    private readonly IFramework _framework;
    private readonly IObjectTable _objects;
    private readonly ICondition _condition;
    private readonly IClientState _clientState;
    private readonly IChatGui _chat;
    private readonly IPluginLog _log;
    private readonly RouteRunner _runner;
    private readonly RouteOverlay _overlay;
    private readonly Func<string?> _hostBusy;
    private readonly TryCounter _tries;

    private Route? _route;
    private int _from;
    private bool _counts;
    private Vector3 _lastPosition;

    /// <param name="hostBusy">Why the host cannot let a replay start now ("a trip is running"), or null.</param>
    public RouteBench(IFramework framework, IObjectTable objects, ICondition condition, IClientState clientState,
        IChatGui chat, IPluginLog log, RouteRunner runner, RouteOverlay overlay, Func<string?> hostBusy, TryCounter tries)
    {
        _framework = framework;
        _objects = objects;
        _condition = condition;
        _clientState = clientState;
        _chat = chat;
        _log = log;
        _runner = runner;
        _overlay = overlay;
        _hostBusy = hostBusy;
        _tries = tries;
        _runner.Warning += OnWarning;
        _framework.Update += OnUpdate;
    }

    /// <summary>A replay ended: the message shown in chat, and whether it failed.</summary>
    public event Action<string, bool>? Ended;

    public bool IsRunning => _route is not null;

    /// <summary>What the replay is doing, for the editor, or null.</summary>
    public string? Status => _route is null ? null : _runner.Status ?? $"Replaying {_route.Name} from point {_from + 1}...";

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        _runner.Warning -= OnWarning;
        if (IsRunning)
        {
            _runner.Stop();
            _route = null;
        }
    }

    /// <param name="index">Index of the point to start from (shown to the player as index + 1).</param>
    /// <param name="saved">The route has no unsaved change. A replay of a saved route from its first point is a full
    /// try and counts.</param>
    public bool Start(Route route, int index, bool saved)
    {
        var refusal = Refusal(route, index);
        if (refusal is not null)
        {
            _chat.PrintError(refusal, RoutesModule.ChatTag);
            _log.Info($"{route.Name}: replay from point {index + 1} refused, {refusal}");
            return false;
        }

        var player = _objects.LocalPlayer!;
        _route = route;
        _from = index;
        _counts = saved && index == 0;
        _lastPosition = player.Position;
        _runner.Start(route.Points, index, route.Name);
        if (_overlay.Name == route.Name)
        {
            _overlay.Next = index;
        }

        _chat.Print($"Replaying {route.Name} from point {index + 1}.", RoutesModule.ChatTag);
        _log.Info($"{route.Name}: replay from point {index + 1}/{route.Points.Count} at {player.Position}");
        return true;
    }

    public void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        End($"Replay of {_route!.Name} from point {_from + 1} stopped.", error: false);
    }

    private string? Refusal(Route route, int index)
    {
        if (IsRunning)
        {
            return "A replay is already running: stop it first.";
        }

        if (_objects.LocalPlayer is not { } player)
        {
            return "Log in first.";
        }

        if (_hostBusy() is { } busy)
        {
            return $"Cannot replay now: {busy}.";
        }

        if (index < 0 || index >= route.Points.Count)
        {
            return $"{route.Name} has no point {index + 1}.";
        }

        if (_clientState.TerritoryType != route.Territory)
        {
            return $"{route.Name} is in another zone: go there first.";
        }

        if (_condition[ConditionFlag.Mounted])
        {
            return "Dismount first.";
        }

        if (Vector3.Distance(player.Position, route.Points[index].At) > StartReach)
        {
            return $"Stand on point {index + 1} first, it is shown on screen.";
        }

        return null;
    }

    private void OnUpdate(IFramework framework)
    {
        if (_route is not { } route)
        {
            return;
        }

        if (_clientState.TerritoryType != route.Territory || _objects.LocalPlayer is not { } player)
        {
            End($"Replay of {route.Name} stopped: you left the zone.", error: true);
            return;
        }

        if (Vector3.Distance(player.Position, _lastPosition) > RouteAttempts.TeleportStep)
        {
            End($"Replay of {route.Name} stopped: you were moved away ({player.Position}).", error: true);
            return;
        }

        _lastPosition = player.Position;
        var state = _runner.Update();
        if (_overlay.Name == route.Name)
        {
            _overlay.Next = Math.Min(_runner.Reached, route.Points.Count - 1);
        }

        if (_counts && state is RunnerState.Done or RunnerState.Failed)
        {
            _tries.Count([new RoutePart(route.Name, route.Points)], _runner.Reached, _runner.End);
        }

        switch (state)
        {
            case RunnerState.Done:
                End($"Route {route.Name} replayed from point {_from + 1}: done.", error: false);
                break;
            case RunnerState.Failed:
                End($"Route {route.Name} replayed from point {_from + 1}: {_runner.FailReason ?? "failed."}", error: true);
                break;
        }
    }

    private void End(string message, bool error)
    {
        var route = _route!;
        _route = null;
        _runner.Stop();
        if (_overlay.Name == route.Name)
        {
            _overlay.Next = null;
        }

        if (error)
        {
            _chat.PrintError(message, RoutesModule.ChatTag);
            _log.Warning(message);
        }
        else
        {
            _chat.Print(message, RoutesModule.ChatTag);
            _log.Info(message);
        }

        Ended?.Invoke(message, error);
    }

    private void OnWarning(string message)
    {
        if (IsRunning)
        {
            _chat.PrintError(message, RoutesModule.ChatTag);
            _log.Info($"{_route!.Name}: {message}");
        }
    }
}
