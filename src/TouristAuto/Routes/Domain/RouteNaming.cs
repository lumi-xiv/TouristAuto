using System.Collections.Generic;
using System.Linq;

namespace TouristAuto.Routes;

/// <summary>What a route is called for the player: a "jump puzzle" only when it takes several jumps. One jump down onto a
/// roof (vista 205) is not one, nor a way down a cliff without any (vista 50).</summary>
public static class RouteNaming
{
    /// <summary>Fewer jumps are only a route.</summary>
    public const int PuzzleJumps = 4;

    /// <param name="route">Null: a puzzle whose route is not recorded yet.</param>
    /// <param name="follows">It starts where another puzzle ends (vista 195, after 168): part of a puzzle, whatever its jumps.</param>
    public static bool IsJumpPuzzle(IReadOnlyList<RoutePoint>? route, bool follows = false) =>
        route is null || follows || route.Count(p => p.Jump) >= PuzzleJumps;

    public static string Of(IReadOnlyList<RoutePoint>? route) => IsJumpPuzzle(route) ? "jump puzzle" : "route";

    /// <summary>At the start of a line.</summary>
    public static string Title(IReadOnlyList<RoutePoint>? route, bool follows = false) => IsJumpPuzzle(route, follows) ? "Jump puzzle" : "Route";
}
