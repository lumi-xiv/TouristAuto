using System.Collections.Generic;
using System.Linq;
using TouristAuto.Routes;

namespace TouristAuto.Domain;

/// <summary>Name of the jump route of a vista: "vista-035".</summary>
public static class VistaRouteName
{
    public static string Of(int number) => $"vista-{number:000}";
}

/// <summary>
/// Jump puzzles that start where another one ends: vista 195 is reached by jumping from the roof of vista 168. The
/// lead of a puzzle is the route of the puzzles to do before it (without their emote), in order.
/// </summary>
public static class RouteChain
{
    public static IReadOnlyList<RoutePart>? LeadParts(int number, IReadOnlyDictionary<int, JumpPuzzle> puzzles, out string? problem)
    {
        problem = null;
        var chain = new List<int>();
        var seen = new HashSet<int> { number };
        var current = number;
        while (puzzles.TryGetValue(current, out var puzzle) && puzzle.After is { } before)
        {
            if (!seen.Add(before))
            {
                problem = $"#{number}: the \"after\" chain loops";
                return null;
            }

            if (!puzzles.TryGetValue(before, out var previous) || previous.Route is not { Count: > 0 })
            {
                problem = $"#{current} comes after #{before}, which has no recorded route";
                return null;
            }

            chain.Add(before);
            current = before;
        }

        if (chain.Count == 0)
        {
            return null;
        }

        chain.Reverse();
        return chain.Select(n => new RoutePart(VistaRouteName.Of(n), puzzles[n].Route!)).ToList();
    }
}
