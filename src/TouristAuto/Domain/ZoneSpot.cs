using System;
using System.Numerics;

namespace TouristAuto.Domain;

/// <summary>
/// Where to stand in the zone of a vista when the trip ended just outside: a few steps in a straight line, over ground
/// that goes on all the way (the top of a pillar may be narrower than the search).
/// </summary>
public static class ZoneSpot
{
    /// <summary>From the sides, to call the feet inside without a doubt.</summary>
    public const float SafeMargin = 0.05f;

    /// <summary>More margin than this is not worth more steps.</summary>
    public const float GoodMargin = 0.3f;

    /// <summary>The ground is looked for this far above and below the feet; beyond, it is another floor.</summary>
    public const float MaxStep = 0.5f;

    public const float MaxWalk = 3f;

    private const float GroundEvery = 0.25f;

    /// <summary>Standing on the edge of a ledge, the middle of the feet is over the void: the ground may start this far.</summary>
    private const float MaxOverEdge = 0.5f;

    /// <summary>Highest step on the way (the one of vista 1 is 0.40y). Slopes too steep are not ground to begin with.</summary>
    private const float MaxRise = 0.5f;

    /// <summary>A place this close to one that could not be reached is not another try.</summary>
    private const float SameSpot = 0.3f;

    private const float FinestGrid = 0.1f;
    private const float WidestGrid = 0.5f;

    /// <param name="ground">Height of the ground there, close to the height of the feet, or null.</param>
    /// <param name="refused">Place of the first try, not reached.</param>
    public static Vector3? Choose(VistaZone zone, Vector3 feet, Func<Vector2, float?> ground, Vector3? refused = null)
    {
        if (-zone.Margin(feet) > MaxWalk)
        {
            return null;
        }

        var needed = float.Min(SafeMargin, float.Min(zone.HalfSize.X, float.Min(zone.HalfSize.Y, zone.HalfSize.Z)) / 2);
        var stepsX = Steps(zone.HalfSize.X);
        var stepsZ = Steps(zone.HalfSize.Z);
        Vector3? best = null;
        var bestScore = float.NegativeInfinity;
        for (var i = -stepsX; i <= stepsX; i++)
        {
            for (var j = -stepsZ; j <= stepsZ; j++)
            {
                var place = zone.At(new Vector2(zone.HalfSize.X * i / stepsX, zone.HalfSize.Z * j / stepsZ));
                var walk = SpotCheck.Horizontal(place, feet);
                if (walk > MaxWalk || ground(new Vector2(place.X, place.Z)) is not { } height)
                {
                    continue;
                }

                place.Y = height;
                var margin = zone.Margin(place);
                // Up to the good margin, 1 cm more is worth 10 cm more steps, or 2 cm off the straight line to the vista.
                var score = float.Min(margin, GoodMargin) - walk * 0.1f - OffLine(place, feet, zone.Center) * 0.5f;
                if (margin < needed || score <= bestScore || (refused is { } no && Vector3.Distance(no, place) < SameSpot)
                    || !IsGroundAllTheWay(feet, place, ground))
                {
                    continue;
                }

                best = place;
                bestScore = score;
            }
        }

        return best;
    }

    /// <summary>Distance on the ground plane from the place to the line that goes from the feet to the vista.</summary>
    private static float OffLine(Vector3 place, Vector3 feet, Vector3 vista)
    {
        var line = new Vector2(vista.X - feet.X, vista.Z - feet.Z);
        var to = new Vector2(place.X - feet.X, place.Z - feet.Z);
        var length = line.Length();
        return length < 0.01f ? to.Length() : float.Abs((line.X * to.Y) - (line.Y * to.X)) / length;
    }

    private static int Steps(float halfSize) => int.Max(1, (int)MathF.Ceiling(halfSize / float.Clamp(halfSize / 5, FinestGrid, WidestGrid)));

    private static bool IsGroundAllTheWay(Vector3 feet, Vector3 place, Func<Vector2, float?> ground)
    {
        var from = new Vector2(feet.X, feet.Z);
        var to = new Vector2(place.X, place.Z);
        var samples = int.Max(1, (int)MathF.Ceiling(Vector2.Distance(from, to) / GroundEvery));
        var last = feet.Y;
        var onGround = ground(from) is not null;
        for (var i = 1; i <= samples; i++)
        {
            var at = Vector2.Lerp(from, to, (float)i / samples);
            if (ground(at) is not { } height)
            {
                if (onGround || Vector2.Distance(from, at) > MaxOverEdge)
                {
                    return false;
                }

                continue;
            }

            if (float.Abs(height - last) > MaxRise)
            {
                return false;
            }

            onGround = true;
            last = height;
        }

        return true;
    }
}
