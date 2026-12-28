using System;
using System.Numerics;

namespace TouristAuto.Routes;

/// <summary>Where to draw the hint of something that is off screen.</summary>
public static class ScreenEdge
{
    /// <summary>The point of the screen's border met from its centre in the direction of <paramref name="target"/>.</summary>
    /// <param name="origin">Top left corner of the screen.</param>
    /// <param name="margin">Distance kept from the real border (pixels).</param>
    public static Vector2 Towards(Vector2 target, Vector2 origin, Vector2 size, float margin)
    {
        var half = size / 2f - new Vector2(margin);
        var centre = origin + size / 2f;
        var direction = target - centre;
        if (direction.LengthSquared() < 1f)
        {
            direction = Vector2.UnitY; // right on the centre: no direction, the bottom means "behind you"
        }

        var scale = MathF.Min(
            direction.X == 0f ? float.MaxValue : half.X / MathF.Abs(direction.X),
            direction.Y == 0f ? float.MaxValue : half.Y / MathF.Abs(direction.Y));
        return centre + direction * scale;
    }
}
