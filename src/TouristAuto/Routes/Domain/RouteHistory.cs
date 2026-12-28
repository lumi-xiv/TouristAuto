using System.Collections.Generic;
using System.Linq;

namespace TouristAuto.Routes;

/// <summary>A route as it was, with the point selected then.</summary>
public sealed record RouteState(IReadOnlyList<RoutePoint> Points, int Selected);

/// <summary>
/// Undo and redo for the route editor: <see cref="Record"/> the route just before each change; <see cref="Undo"/>
/// gives back the route before the last change, <see cref="Redo"/> the change undone. A new change forgets what
/// could be redone. Every state kept is a copy.
/// </summary>
public sealed class RouteHistory
{
    private readonly Stack<RouteState> _undo = new();
    private readonly Stack<RouteState> _redo = new();

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Keeps the route as it is before a change.</summary>
    public void Record(IReadOnlyList<RoutePoint> points, int selected)
    {
        _undo.Push(Copy(points, selected));
        _redo.Clear();
    }

    /// <param name="current">The route now, kept for <see cref="Redo"/>.</param>
    /// <returns>The route before the last change, or null when there is none.</returns>
    public RouteState? Undo(IReadOnlyList<RoutePoint> current, int selected) => Move(_undo, _redo, current, selected);

    /// <returns>The route as it was before the last undo, or null when there is none.</returns>
    public RouteState? Redo(IReadOnlyList<RoutePoint> current, int selected) => Move(_redo, _undo, current, selected);

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private static RouteState? Move(Stack<RouteState> from, Stack<RouteState> to, IReadOnlyList<RoutePoint> current, int selected)
    {
        if (!from.TryPop(out var state))
        {
            return null;
        }

        to.Push(Copy(current, selected));
        return state;
    }

    private static RouteState Copy(IReadOnlyList<RoutePoint> points, int selected) => new(points.ToList(), selected);
}
