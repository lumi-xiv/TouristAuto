using System.Collections.Generic;
using TouristAuto.Routes;

namespace TouristAuto.Domain;

/// <summary>
/// The jump puzzle of a vista once its local route is known: the local route takes the place of the built-in one
/// and the rest (start, guide, "after") is kept. A vista with no puzzle in the built-in data gets one from its local
/// route alone (recorded in game, not yet added to vistas.jsonc).
/// </summary>
public static class PuzzleMerge
{
    public static JumpPuzzle? With(JumpPuzzle? builtIn, IReadOnlyList<RoutePoint>? local) =>
        local is null ? builtIn
        : builtIn is null ? new JumpPuzzle(null, null, local)
        : builtIn with { Route = local };
}
