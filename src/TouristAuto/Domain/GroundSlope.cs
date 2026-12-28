using System.Numerics;

namespace TouristAuto.Domain;

/// <summary>Is a surface hit from above ground one can stand on?</summary>
public static class GroundSlope
{
    /// <summary>Vertical part of the normal of the steepest ground (about 50 degrees).</summary>
    private const float MinUp = 0.64f;

    private const float NoLength = 1e-6f;

    /// <param name="normal">From the game, which leaves it empty for some objects: the triangle then tells.</param>
    /// <returns>True too when nothing is known: the heights along the way are checked anyway (see <see cref="ZoneSpot"/>).</returns>
    public static bool IsWalkable(Vector3 normal, Vector3 a, Vector3 b, Vector3 c)
    {
        var up = normal.LengthSquared() > NoLength ? normal : Vector3.Cross(b - a, c - a);
        return up.LengthSquared() <= NoLength * NoLength || float.Abs(Vector3.Normalize(up).Y) >= MinUp;
    }
}
