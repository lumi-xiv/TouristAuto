using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace TouristAuto.Domain;

public enum ZoneShape
{
    Box,
    Cylinder,
}

/// <summary>
/// Where the game accepts the vista emote: the feet of the player must be inside. A box in most cases, much narrower than
/// 1 yalm for some vistas, never a plain radius (26/12/2026: vista 299 logged 1 cm above the bottom, 283 refused 2 cm
/// below, 232 logged outside the sphere of its radius).
/// </summary>
/// <param name="HalfSize">From the centre to each side; a cylinder has the same X and Z.</param>
/// <param name="Yaw">Rotation around the vertical axis, in radians.</param>
public sealed record VistaZone(Vector3 Center, Vector3 HalfSize, float Yaw, ZoneShape Shape)
{
    public bool Contains(Vector3 feet) => Margin(feet) >= 0;

    /// <summary>Distance to the nearest side; negative outside.</summary>
    public float Margin(Vector3 feet)
    {
        var (beside, vertical) = Beyond(feet);
        return beside <= 0 && vertical <= 0
            ? -float.Max(beside, vertical)
            : -new Vector2(float.Max(beside, 0), float.Max(vertical, 0)).Length();
    }

    /// <summary>Why the emote would not count from there ("0.02y too low"), or <c>null</c> inside.</summary>
    public string? Problem(Vector3 feet)
    {
        var (beside, vertical) = Beyond(feet);
        var parts = new List<string>();
        if (vertical > 0)
        {
            parts.Add($"{Yalms(vertical)} too {(feet.Y < Center.Y ? "low" : "high")}");
        }

        if (beside > 0)
        {
            parts.Add($"{Yalms(beside)} beside it");
        }

        return parts.Count == 0 ? null : string.Join(" and ", parts);
    }

    /// <summary>A place of the zone, at the height of its centre. <paramref name="local"/> is along its own sides.</summary>
    public Vector3 At(Vector2 local)
    {
        var (sin, cos) = MathF.SinCos(Yaw);
        return Center + new Vector3(local.X * cos + local.Y * sin, 0, local.Y * cos - local.X * sin);
    }

    /// <summary>How far beyond the sides, on the ground plane and in height; negative inside.</summary>
    private (float Beside, float Vertical) Beyond(Vector3 feet)
    {
        var offset = feet - Center;
        var vertical = float.Abs(offset.Y) - HalfSize.Y;
        if (Shape == ZoneShape.Cylinder)
        {
            return (new Vector2(offset.X, offset.Z).Length() - HalfSize.X, vertical);
        }

        var (sin, cos) = MathF.SinCos(Yaw);
        var x = float.Abs(offset.X * cos - offset.Z * sin) - HalfSize.X;
        var z = float.Abs(offset.X * sin + offset.Z * cos) - HalfSize.Z;
        return (x > 0 && z > 0 ? new Vector2(x, z).Length() : float.Max(x, z), vertical);
    }

    private static string Yalms(float length) => length.ToString(length < 1 ? "0.00" : "0.0", CultureInfo.InvariantCulture) + "y";
}
