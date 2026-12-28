using System.Globalization;
using System.Numerics;

namespace TouristAuto.Domain;

/// <summary>
/// Is the reachable spot good enough to log the vista? The game decides on a real attempt; on a replay (or a
/// dry run) this is the only check, so it flags the data that would fail for real.
/// </summary>
public static class SpotCheck
{
    /// <summary>Vista points usually sit about 1 yalm above the ground; more than this means a ledge or a shelf.</summary>
    public const float MaxClimb = 2f;

    public const float MaxGap = 4f;

    /// <summary>
    /// Horizontal distance to the vista point allowed when the emote is played. The game's own radius is not known:
    /// 1 yalm is a cautious start, to adjust with the distances logged on real attempts.
    /// </summary>
    public const float MaxEmoteDistance = 1f;

    /// <summary>What is wrong with playing the emote at <paramref name="player"/> for the vista point <paramref name="target"/>, or <c>null</c>.</summary>
    public static string? EmoteProblem(Vector3 target, Vector3 player)
    {
        // The vertical check comes first: standing under a shelf is the case to name.
        var below = target.Y - player.Y;
        if (below > MaxClimb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"emote played {below:0.0}y below the vista point");
        }

        var horizontal = Horizontal(target, player);
        return horizontal > MaxEmoteDistance
            ? string.Create(CultureInfo.InvariantCulture, $"emote played {horizontal:0.0}y from the vista point")
            : null;
    }

    public static float Horizontal(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));

    /// <summary>What is wrong with reaching <paramref name="reachable"/> for the vista point <paramref name="target"/>, or <c>null</c>.</summary>
    public static string? Problem(Vector3 target, Vector3 reachable)
    {
        var climb = target.Y - reachable.Y;
        if (climb > MaxClimb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"vista point is {climb:0.0}y above the walkable ground, it probably needs a jump");
        }

        var gap = Vector3.Distance(target, reachable);
        return gap > MaxGap
            ? string.Create(CultureInfo.InvariantCulture, $"reachable spot {gap:0}y from the vista point, check the position")
            : null;
    }
}
