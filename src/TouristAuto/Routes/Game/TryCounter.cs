using System;
using System.Collections.Generic;
using Dalamud.Plugin.Services;

namespace TouristAuto.Routes;

/// <summary>Counts the full tries of trips and editor replays in the <see cref="RouteTally"/>, one log line each.</summary>
public sealed class TryCounter(RouteTally tally, IPluginLog log)
{
    /// <param name="parts">The routes replayed in a row, from the first point of the first one.</param>
    /// <param name="reached">Points reached, counted over all the parts.</param>
    public void Count(IReadOnlyList<RoutePart> parts, int reached, RouteEnd end)
    {
        foreach (var (part, failedAfter) in RouteAttempts.Read(parts, reached, end))
        {
            tally.Record(part.Name, part.Points, failedAfter, DateTimeOffset.UtcNow);
            var entry = tally.For(part.Name, part.Points)!;
            log.Info($"{part.Name}: try counted, {(failedAfter is { } point ? $"failed after point {point}" : "reached the end")} "
                     + $"({entry.Successes}/{entry.Tries})");
        }
    }
}
