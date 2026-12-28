using System.Numerics;

namespace TouristAuto.Domain;

/// <summary>Where to go for a vista.</summary>
/// <param name="Goal">Where the emote is played.</param>
/// <param name="Approach">A position given for the vista but out of its zone: near a door, below a branch. It only helps a
/// trip that cannot find its way to the goal.</param>
public readonly record struct VistaAim(Vector3 Goal, Vector3? Approach)
{
    /// <param name="zone">Null when it could not be read: any position given for the vista is then trusted.</param>
    /// <param name="vistaPoint">From the game: the centre of the zone.</param>
    /// <param name="corrected">Shipped with the plugin.</param>
    /// <param name="saved">By the player; comes before the shipped one.</param>
    public static VistaAim For(VistaZone? zone, Vector3 vistaPoint, Vector3? corrected, Vector3? saved)
    {
        if (zone is null)
        {
            return new VistaAim(saved ?? corrected ?? vistaPoint, null);
        }

        var goal = In(saved) ?? In(corrected) ?? vistaPoint;
        var approach = Out(saved) ?? Out(corrected);
        return new VistaAim(goal, approach);

        Vector3? In(Vector3? position) => position is { } p && zone.Contains(p) ? p : null;
        Vector3? Out(Vector3? position) => position is { } p && !zone.Contains(p) ? p : null;
    }
}
