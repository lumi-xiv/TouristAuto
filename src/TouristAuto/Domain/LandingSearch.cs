using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace TouristAuto.Domain;

/// <param name="Cost">Of the walk from there to the vista.</param>
/// <param name="Beside">In the zone, or a few steps from it: no walk to ask for after the landing.</param>
public readonly record struct LandingPlace(Vector3 Floor, float Cost, bool Beside);

/// <summary>
/// Where to land near a vista no mount can land on: under a roof, on a ledge, on a branch. MappingTheRealm would then go
/// there on the ground from the aetheryte (#045, 26/12/2026: 347 yalms and a fall of 22 yalms). These are the rules; the
/// questions about the ground are asked in game by <c>LandingFinder</c>.
/// </summary>
public static class LandingSearch
{
    /// <summary>How many floors are looked at closely. The first ones may all be under the same roof as the vista.</summary>
    public const int MaxPaths = 24;

    /// <summary>How many of them are tried: the ground may look fine and the mount hang above it (#063, #066, 26/12/2026).</summary>
    public const int MaxLandings = 3;

    /// <summary>The floor is looked for from these heights above the goal: its own level, then the top of the cliff.</summary>
    public static readonly IReadOnlyList<float> LookFrom = [3f, 15f, 30f];

    /// <summary>Radius and number of places of each ring around the goal.</summary>
    private static readonly (float Radius, int Places)[] Rings =
        [(2, 8), (4, 8), (6, 8), (9, 12), (12, 12), (16, 12), (20, 16), (25, 16), (30, 16)];

    /// <summary>Two floors closer than this are the same place.</summary>
    private const float Apart = 3f;

    /// <summary>The floor found under the approach.</summary>
    private const float AtApproach = 1.5f;

    /// <summary>A longer walk is no better than the trip on the ground.</summary>
    private const float MaxWalk = 120f;

    /// <summary>10.9 yalms cost 10% of the HP, 22.4 cost 45% (26/12/2026).</summary>
    private const float MaxFall = 15f;

    /// <summary>Less than this is a step, not a fall.</summary>
    private const float Step = 1f;
    private const float FallCost = 3f;

    /// <summary>The path must end where the emote can be played from.</summary>
    private const float EndsBeside = 1.2f;
    private const float EndsAbove = 1.5f;

    /// <summary>The last steps into the zone need no path.</summary>
    private const float Beside = 1.5f;

    /// <summary>Places at the height of the goal, the approach first.</summary>
    public static IReadOnlyList<Vector3> Places(Vector3 goal, Vector3? approach)
    {
        var places = new List<Vector3>();
        if (approach is { } known)
        {
            places.Add(known);
        }

        foreach (var (radius, count) in Rings)
        {
            places.AddRange(Ring(goal, radius, count));
        }

        return places;
    }

    /// <summary>The goal and a ring around it, within the radius asked to MappingTheRealm.</summary>
    public static IReadOnlyList<Vector3> Around(Vector3 goal, float radius) => [goal, .. Ring(goal, radius * 0.7f, 8)];

    /// <summary>The floors worth a path, closest first. Height counts double: the foot of a cliff is close on the map only.
    /// The floor of the approach comes before all others.</summary>
    public static IReadOnlyList<Vector3> Nearest(IEnumerable<Vector3> floors, Vector3 goal, Vector3? approach)
    {
        var kept = new List<Vector3>();
        foreach (var floor in floors.OrderBy(f => approach is { } known && Vector3.Distance(f, known) <= AtApproach ? 0 : 1)
                     .ThenBy(f => SpotCheck.Horizontal(f, goal) + 2 * float.Abs(f.Y - goal.Y)))
        {
            if (kept.All(k => Vector3.Distance(k, floor) >= Apart))
            {
                kept.Add(floor);
                if (kept.Count == MaxPaths)
                {
                    break;
                }
            }
        }

        return kept;
    }

    /// <summary>The walk is at least the straight line: is the floor worth a look, with a walk of that cost already found?</summary>
    public static bool CanBeat(Vector3 floor, Vector3 goal, float bestCost) => Vector3.Distance(floor, goal) < bestCost;

    public static bool Arrives(IReadOnlyList<Vector3> path, Vector3 goal) =>
        path.Count > 0 && SpotCheck.Horizontal(path[^1], goal) <= EndsBeside && float.Abs(path[^1].Y - goal.Y) <= EndsAbove;

    /// <summary>The places to try, best first: the approach, where someone did land, then the shortest walks.</summary>
    public static IReadOnlyList<LandingPlace> Rank(IEnumerable<LandingPlace> places, Vector3? approach) =>
        [.. places.OrderBy(p => p.Beside ? 2 : approach is { } known && Vector3.Distance(p.Floor, known) <= AtApproach ? 0 : 1)
            .ThenBy(p => p.Cost).Take(MaxLandings)];

    /// <summary>What the walk from a floor to the goal costs, in yalms, or null when it is no use.</summary>
    public static float? Cost(IReadOnlyList<Vector3> path, Vector3 goal)
    {
        if (!Arrives(path, goal))
        {
            return null;
        }

        var walk = 0f;
        var cost = 0f;
        for (var i = 1; i < path.Count; i++)
        {
            var length = Vector3.Distance(path[i - 1], path[i]);
            var down = path[i - 1].Y - path[i].Y;
            walk += length;
            cost += length;
            if (down > Step && down > SpotCheck.Horizontal(path[i - 1], path[i]))
            {
                if (down > MaxFall)
                {
                    return null;
                }

                cost += FallCost * down;
            }
        }

        return walk > MaxWalk ? null : cost;
    }

    /// <summary>Close enough to the zone for the last steps, even when no path leads there.</summary>
    public static bool IsBeside(VistaZone? zone, Vector3 floor) => zone is not null && -zone.Margin(floor) <= Beside;

    private static IEnumerable<Vector3> Ring(Vector3 centre, float radius, int count) =>
        Enumerable.Range(0, count).Select(i =>
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * i / count);
            return centre + new Vector3(sin * radius, 0, cos * radius);
        });
}
