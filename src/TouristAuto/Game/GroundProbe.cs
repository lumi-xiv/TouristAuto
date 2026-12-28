using System.Globalization;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// The ground as the game itself collides with it. The mesh of vnavmesh is a few centimetres off, too much where a
/// vista is refused for 2 (vista 283).
/// </summary>
public static unsafe class GroundProbe
{
    /// <summary>From just above the feet to just below: a roof, a table or another floor is not taken for the ground.</summary>
    private const float Reach = ZoneSpot.MaxStep;

    /// <summary>Set on every surface a character was seen standing on: 0x7001 to 0x700B for the ground, 0x2004 to 0x200A for
    /// objects, which the usual question to the game leaves out (#015, #028, #040, #042, #069, #251, 26/12/2026).</summary>
    private const ulong Solid = 0x2000;

    /// <summary>Height of the ground at <paramref name="at"/> (X, Z), within half a yalm of <paramref name="feetY"/>.</summary>
    public static float? HeightAt(Vector2 at, float feetY) =>
        Cast(at, feetY, out var hit) && GroundSlope.IsWalkable(hit.Normal, hit.V1, hit.V2, hit.V3) ? hit.Point.Y : null;

    /// <summary>What is under the feet, for the log: the places are chosen on it.</summary>
    public static string Describe(Vector3 feet)
    {
        if (!Cast(new Vector2(feet.X, feet.Z), feet.Y, out var hit))
        {
            // Some supports are of another material (#047 Quarrymill, 26/12/2026): which one, to look for them too.
            return CastAny(feet, Reach, out var other)
                ? string.Create(CultureInfo.InvariantCulture, $"no usual ground under the feet, material 0x{other.Material:X} {other.Point.Y - feet.Y:+0.000;-0.000;0.000}y from them")
                : "nothing probed under the feet";
        }

        var walkable = GroundSlope.IsWalkable(hit.Normal, hit.V1, hit.V2, hit.V3);
        return string.Create(CultureInfo.InvariantCulture,
            $"{(walkable ? "ground" : "a surface too steep")} probed {hit.Point.Y - feet.Y:+0.000;-0.000;0.000}y from the feet (normal {hit.Normal:0.00}, material 0x{hit.Material:X})");
    }

    /// <summary>Why no place was found in the zone, for the log: where there is ground around the feet and in the zone, at any
    /// height of it.</summary>
    public static string Survey(VistaZone zone, Vector3 feet)
    {
        const int Side = 4;
        var around = 0;
        for (var i = 0; i < 8; i++)
        {
            var (sin, cos) = float.SinCos(i * float.Pi / 4);
            around += HeightAt(new Vector2(feet.X + (0.3f * sin), feet.Z + (0.3f * cos)), feet.Y) is null ? 0 : 1;
        }

        var near = 0;
        var other = 0;
        float? lowest = null;
        float? highest = null;
        for (var i = -Side; i <= Side; i++)
        {
            for (var j = -Side; j <= Side; j++)
            {
                var at = zone.At(new Vector2(zone.HalfSize.X * i / Side, zone.HalfSize.Z * j / Side));
                near += HeightAt(new Vector2(at.X, at.Z), feet.Y) is null ? 0 : 1;
                if (CastAny(at with { Y = zone.Center.Y }, zone.HalfSize.Y + Reach, out var hit))
                {
                    other++;
                    lowest = float.Min(lowest ?? hit.Point.Y, hit.Point.Y);
                    highest = float.Max(highest ?? hit.Point.Y, hit.Point.Y);
                }
            }
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"ground at {around} of 8 places 0.3y around the feet, at {near} of 81 places of the zone near their height; anything at {other} of 81, from {lowest:0.00} to {highest:0.00} (zone {zone.Center.Y - zone.HalfSize.Y:0.00} to {zone.Center.Y + zone.HalfSize.Y:0.00})");
    }

    /// <summary>Whatever the material and the layer.</summary>
    /// <param name="reach">Above and below <paramref name="feet"/>.</param>
    private static bool CastAny(Vector3 feet, float reach, out RaycastHit hit) => Cast(feet, reach, material: 0, out hit);

    private static bool Cast(Vector3 feet, float reach, ulong material, out RaycastHit hit)
    {
        hit = default;
        var framework = Framework.Instance();
        if (framework == null || framework->BGCollisionModule == null)
        {
            return false;
        }

        var origin = feet + new Vector3(0, reach, 0);
        var down = -Vector3.UnitY;
        var filter = new RaycastMaterialFilter { Mask = material == 0 ? ulong.MaxValue : material, Value = material };
        fixed (RaycastHit* result = &hit)
        {
            return framework->BGCollisionModule->RaycastMaterialFilter(result, &origin, &down, 2 * reach, -1, (int*)&filter);
        }
    }

    private static bool Cast(Vector2 at, float feetY, out RaycastHit hit) =>
        Cast(new Vector3(at.X, feetY, at.Y), Reach, Solid, out hit);
}
