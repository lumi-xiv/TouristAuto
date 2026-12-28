using System;
using System.Collections.Generic;
using Dalamud.Plugin.Services;

namespace TouristAuto.Routes;

/// <summary>
/// Tells from which point a route would go on if the player had fallen where they stand, without moving: every point
/// counts as already reached. To check the choice without having to fall.
/// </summary>
public sealed class ResumeCheck : IDisposable
{
    private readonly IFramework _framework;
    private readonly IClientState _clientState;
    private readonly IChatGui _chat;
    private readonly IPluginLog _log;
    private readonly RouteResumer _resumer;
    private readonly Func<string?> _hostBusy;

    private string _label = string.Empty;
    private uint _territory;
    private int _count;

    /// <param name="hostBusy">Why the host cannot do it now ("a trip is running"), or null.</param>
    public ResumeCheck(IFramework framework, IClientState clientState, IChatGui chat, IPluginLog log, RouteResumer resumer, Func<string?> hostBusy)
    {
        _framework = framework;
        _clientState = clientState;
        _chat = chat;
        _log = log;
        _resumer = resumer;
        _hostBusy = hostBusy;
        _framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        _resumer.Stop();
    }

    /// <summary>Forgets the check going on (a trip starts).</summary>
    public void Stop() => _resumer.Stop();

    public void Run(IReadOnlyList<RoutePoint> route, uint territory, string label)
    {
        var refusal = _hostBusy() is { } busy ? $"Cannot check now: {busy}."
            : _clientState.TerritoryType != territory ? $"The route of {label} is in another zone: go there first."
            : null;
        if (refusal is not null)
        {
            _chat.PrintError(refusal, RoutesModule.ChatTag);
            return;
        }

        _label = label;
        _territory = territory;
        _count = route.Count;
        _resumer.Start(route, route.Count, $"{label} (check)", walk: false);
    }

    private void OnUpdate(IFramework framework)
    {
        if (!_resumer.IsActive)
        {
            return;
        }

        if (_clientState.TerritoryType != _territory)
        {
            _resumer.Stop();
            return;
        }

        var message = _resumer.Update() switch
        {
            ResumeState.Ready => $"{_label}: after a fall here, the route would go on from point {_resumer.Point + 1}/{_count}.",
            ResumeState.NotFound => $"{_label}: after a fall here, the route would start again from point 1 (no point can be walked to).",
            ResumeState.MovedAway => $"{_label}: check stopped, you were moved away.",
            _ => null,
        };
        if (message is not null)
        {
            _chat.Print(message, RoutesModule.ChatTag);
            _log.Info(message);
        }
    }
}
