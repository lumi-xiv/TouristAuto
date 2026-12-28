using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Config;
using Dalamud.Plugin.Services;

namespace TouristAuto.Routes;

/// <summary>
/// Lifts the frame rate limits the game sets on itself (window in the background, player away) while jumps are
/// replayed, then puts the player's settings back: at 15 fps the jumps fail (see <see cref="FramePace"/>).
/// </summary>
/// <param name="lifted">Options lifted and not put back yet, with the player's value, kept by the host on disk: they are put back at the next
/// start if the game stopped in between.</param>
/// <param name="save">Called after every change of <paramref name="lifted"/>.</param>
public sealed class FrameLimits(IGameConfig config, IPluginLog log, IDictionary<string, uint> lifted, Action save)
{
    private static readonly SystemConfigOption[] Options = [SystemConfigOption.FPSInActive, SystemConfigOption.FPSDownAFK];

    public void Lift()
    {
        foreach (var option in Options)
        {
            try
            {
                if (!config.TryGet(option, out uint value) || value == 0)
                {
                    continue;
                }

                lifted[option.ToString()] = value;
                save(); // before the change: never lifted without a trace
                config.Set(option, 0u);
                log.Info($"frame limit {option} lifted for the jumps");
            }
            catch (Exception e)
            {
                log.Warning(e, $"frame limit {option} could not be lifted");
            }
        }
    }

    /// <summary>Puts back what <see cref="Lift"/> changed. Does nothing otherwise.</summary>
    public void Restore()
    {
        foreach (var option in Options.Where(o => lifted.ContainsKey(o.ToString())))
        {
            try
            {
                config.Set(option, lifted[option.ToString()]);
                lifted.Remove(option.ToString());
                save();
                log.Info($"frame limit {option} put back");
            }
            catch (Exception e)
            {
                log.Warning(e, $"frame limit {option} could not be put back, tried again next time");
            }
        }
    }
}
