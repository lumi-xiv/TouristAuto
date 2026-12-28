using System;
using System.Collections.Generic;

namespace TouristAuto.Routes;

/// <summary>The full tries of one route, kept by the host on disk.</summary>
public sealed class RouteTallyEntry
{
    /// <summary>Fingerprint of the points tried (<see cref="RouteFile.Fingerprint"/>).</summary>
    public string Points { get; set; } = string.Empty;

    public int Tries { get; set; }

    public int Successes { get; set; }

    public DateTimeOffset LastTry { get; set; }

    /// <summary>Last point reached by the last try that failed (0: before point 1), or null when none did.</summary>
    public int? LastFailedAfter { get; set; }
}

/// <summary>
/// How often each route reaches its end when replayed from its first point. It measures the route, not what is done
/// at its end. Other points are another route: the count starts again from zero (author and dates do not matter).
/// </summary>
/// <param name="store">Entries by route name, kept by the host on disk.</param>
/// <param name="save">Called after every change of <paramref name="store"/>.</param>
public sealed class RouteTally(IDictionary<string, RouteTallyEntry> store, Action save)
{
    /// <param name="failedAfter">Last point reached when the try failed, null when it reached the end.</param>
    public void Record(string name, IReadOnlyList<RoutePoint> points, int? failedAfter, DateTimeOffset now)
    {
        var entry = For(name, points);
        if (entry is null)
        {
            entry = new RouteTallyEntry { Points = RouteFile.Fingerprint(points) };
            store[name] = entry;
        }

        entry.Tries++;
        entry.LastTry = now;
        if (failedAfter is null)
        {
            entry.Successes++;
        }
        else
        {
            entry.LastFailedAfter = failedAfter;
        }

        save();
    }

    /// <summary>The count of the route with these points, or null when it was never tried with them.</summary>
    public RouteTallyEntry? For(string name, IReadOnlyList<RoutePoint> points) => For(name, RouteFile.Fingerprint(points));

    /// <summary>The same with a fingerprint already known, cheap enough for every frame.</summary>
    public RouteTallyEntry? For(string name, string fingerprint) =>
        store.TryGetValue(name, out var entry) && entry.Points == fingerprint ? entry : null;
}
