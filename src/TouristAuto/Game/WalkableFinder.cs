using System.Numerics;
using Dalamud.Plugin.Services;

namespace TouristAuto.Game;

/// <summary>
/// Walkable ground near a vista point, widening the search step by step; every attempt is logged to understand
/// hard spots. Level points sit about 1 yalm above the ground (#168 Shiokaze Hostelry: no polygon at the raw
/// point, none within 3/5 y either, 20/12/2026). Only works in the current zone (vnavmesh loads one mesh).
/// </summary>
public sealed class WalkableFinder(VnavIpc vnav, IPluginLog log)
{
    private static readonly (float HalfXz, float HalfY)[] Searches = [(3f, 5f), (8f, 15f), (20f, 40f)];

    public static float MaxSearchRadius => Searches[^1].HalfXz;

    public Vector3? Find(Vista vista, Vector3 target)
    {
        foreach (var (halfXz, halfY) in Searches)
        {
            var found = vnav.NearestPoint(target, halfXz, halfY);
            log.Info($"#{vista.Number:000}: nearest walkable point around {target} within {halfXz}/{halfY}: "
                     + (found is { } f ? $"{f} ({Vector3.Distance(f, target):0.0}y away)" : "none"));
            if (found is not null)
            {
                return found;
            }
        }

        var floor = vnav.PointOnFloor(target, MaxSearchRadius);
        log.Info($"#{vista.Number:000}: floor below {target}: " + (floor is { } p ? $"{p} ({Vector3.Distance(p, target):0.0}y away)" : "none"));
        return floor;
    }
}
