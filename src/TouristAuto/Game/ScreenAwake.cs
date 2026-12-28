using System;
using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;

namespace TouristAuto.Game;

/// <summary>
/// Keeps Windows from turning the screen off, or the PC to sleep, during a tour. With the screen off the game went from 50 to
/// 20 fps, whatever its own limits: every jump puzzle fell (night of 27/12/2026, screen off after 5 minutes).
/// </summary>
/// <param name="needed">A tour is running, and the player did not turn this off.</param>
public sealed class ScreenAwake : IDisposable
{
    private const uint SystemRequired = 0x1;
    private const uint DisplayRequired = 0x2;

    /// <summary>The shortest delay Windows offers before it turns the screen off is one minute.</summary>
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(20);

    private readonly IFramework _framework;
    private readonly IPluginLog _log;
    private readonly Func<bool> _needed;
    private DateTime _nextAt;
    private bool _on;

    public ScreenAwake(IFramework framework, IPluginLog log, Func<bool> needed)
    {
        _framework = framework;
        _log = log;
        _needed = needed;
        _framework.Update += OnUpdate;
    }

    public void Dispose() => _framework.Update -= OnUpdate;

    private void OnUpdate(IFramework framework)
    {
        if (DateTime.UtcNow < _nextAt)
        {
            return;
        }

        _nextAt = DateTime.UtcNow + Every;
        var needed = _needed();
        if (needed)
        {
            // Without ES_CONTINUOUS this only restarts the idle timers: nothing to put back, even if the game stops.
            var done = SetThreadExecutionState(SystemRequired | DisplayRequired) != 0;
            if (!_on)
            {
                _log.Info(done ? "keeping the screen on during the tour" : "Windows refused to keep the screen on during the tour");
            }
        }

        _on = needed;
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
