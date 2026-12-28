using System.Globalization;
using TouristAuto.Routes;

namespace TouristAuto.Domain;

/// <summary>What the windows say about a jump route.</summary>
public static class PuzzleText
{
    /// <param name="credit">Who made it and its check (<see cref="RouteCredit.Line"/>), null without a route.</param>
    public static string Route(int vistaNumber, RouteSource source, int points, int jumps, string? credit) => source switch
    {
        RouteSource.Local => $"{credit} (local, {points} points, {jumps} jumps)",
        RouteSource.BuiltIn => $"{credit} (built-in, {points} points, {jumps} jumps)",
        _ => $"no route yet (/tauto record {vistaNumber})",
    };

    /// <summary>Full tries that reached the end, out of all of them: "14/15".</summary>
    public static string Tally(RouteTallyEntry? entry) => entry is null ? "not tried" : $"{entry.Successes}/{entry.Tries}";

    public static string TallyDetails(RouteTallyEntry? entry)
    {
        if (entry is null)
        {
            return "No full try yet with this version of the route.";
        }

        var last = entry.LastTry.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        var failure = entry.LastFailedAfter switch
        {
            null => string.Empty,
            0 => " Last failure before point 1.",
            { } point => $" Last failure after point {point}.",
        };
        return $"{entry.Tries} full {(entry.Tries == 1 ? "try" : "tries")}, {entry.Successes} reached the end. Last try {last}.{failure}";
    }
}
