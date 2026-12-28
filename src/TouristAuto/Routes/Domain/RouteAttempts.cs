using System.Collections.Generic;

namespace TouristAuto.Routes;

/// <summary>How a replay ended, for the count of tries.</summary>
public enum RouteEnd
{
    /// <summary>Reached the last point.</summary>
    Done,

    /// <summary>The route itself failed: a fall, a wall, a jump that did not start.</summary>
    Failed,

    /// <summary>Stopped, teleported, or a cause the route has nothing to do with.</summary>
    NotCounted,
}

/// <summary>One route of a replay that plays several in a row.</summary>
public sealed record RoutePart(string Name, IReadOnlyList<RoutePoint> Points);

/// <summary>One full try of a route; <paramref name="FailedAfter"/> is null when it reached its end.</summary>
public sealed record RouteAttempt(RoutePart Part, int? FailedAfter);

/// <summary>Turns the end of a replay into tries, each route of the replay counting for itself.</summary>
public static class RouteAttempts
{
    /// <summary>Moved farther than this in one frame: teleported (yalms; a fall moves less).</summary>
    public const float TeleportStep = 20f;

    public static RouteEnd EndOf(bool done, bool failed, bool outsideCause, bool movedAway) =>
        movedAway || outsideCause ? RouteEnd.NotCounted
        : done ? RouteEnd.Done
        : failed ? RouteEnd.Failed
        : RouteEnd.NotCounted;

    /// <param name="parts">The routes played, in order, from the first point of the first one.</param>
    /// <param name="reached">Points reached, counted over all the parts.</param>
    public static IReadOnlyList<RouteAttempt> Read(IReadOnlyList<RoutePart> parts, int reached, RouteEnd end)
    {
        var attempts = new List<RouteAttempt>();
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            // Only the end of the replay tells that the last route was done; the others are, once behind.
            var passed = end == RouteEnd.Done || (i < parts.Count - 1 && reached >= part.Points.Count);
            if (!passed)
            {
                if (end == RouteEnd.Failed)
                {
                    attempts.Add(new RouteAttempt(part, reached));
                }

                break;
            }

            attempts.Add(new RouteAttempt(part, null));
            reached -= part.Points.Count;
        }

        return attempts;
    }
}
