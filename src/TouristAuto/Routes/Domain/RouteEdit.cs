using System.Collections.Generic;
using System.Numerics;

namespace TouristAuto.Routes;

/// <summary>
/// The editor's changes to a route, kept coherent: unticking "jump" also unticks "standing", "sprint" and the run-up;
/// these three only go on a jump point and exclude each other; a run-up is between 0 (none) and
/// <see cref="MaxRunUp"/> yalms; the only point left cannot be deleted. Each method
/// returns false (and changes nothing) when the change is refused or the index is outside the route.
/// </summary>
public static class RouteEdit
{
    /// <summary>Longest run-up, in yalms: the player is at full speed well before (vista 168: 0.18y was too much).</summary>
    public const float MaxRunUp = 1f;

    /// <summary>A recording that ends this close to its goal was meant to end on it (0.04 to 0.20y off by hand, vistas 50,
    /// 112 and 206, 27/12/2026).</summary>
    public const float SnapReach = 0.5f;

    /// <summary>The same from the editor's button, where the player asks for it.</summary>
    public const float AskedReach = 3f;

    /// <summary>The goal may float above the ground: 1y for vista 206. Farther up or down, it is another level.</summary>
    private const float GoalHeight = 2.5f;

    /// <summary>Moves the last point onto <paramref name="goal"/> on the ground plane, at the height it was recorded: that is
    /// the ground. Refused when it is there already, farther than <paramref name="reach"/>, or a takeoff.</summary>
    public static bool EndOn(List<RoutePoint> route, Vector3 goal, float reach)
    {
        if (route.Count == 0 || route[^1] is not { Jump: false } last || System.MathF.Abs(goal.Y - last.At.Y) > GoalHeight)
        {
            return false;
        }

        var off = new Vector2(goal.X - last.At.X, goal.Z - last.At.Z).Length();
        return off >= 0.01f && off <= reach && MoveTo(route, route.Count - 1, new Vector3(goal.X, last.At.Y, goal.Z));
    }

    public static bool MoveTo(List<RoutePoint> route, int i, Vector3 at)
    {
        if (!Inside(route, i))
        {
            return false;
        }

        route[i] = route[i] with { At = at };
        return true;
    }

    /// <summary>Adds a walking point at <paramref name="at"/> after point <paramref name="i"/>; returns its index.</summary>
    public static int InsertAfter(List<RoutePoint> route, int i, Vector3 at)
    {
        var index = Inside(route, i) ? i + 1 : route.Count;
        route.Insert(index, new RoutePoint(at, false));
        return index;
    }

    /// <param name="selection">The point to select afterwards: the next one, or the previous one when the last point
    /// was deleted (the selected index stays valid).</param>
    public static bool Delete(List<RoutePoint> route, int i, out int selection)
    {
        selection = i;
        if (!Inside(route, i) || route.Count <= 1)
        {
            selection = route.Count == 0 ? 0 : System.Math.Clamp(i, 0, route.Count - 1);
            return false;
        }

        route.RemoveAt(i);
        selection = i < route.Count ? i : route.Count - 1;
        return true;
    }

    public static bool SetJump(List<RoutePoint> route, int i, bool jump)
    {
        if (!Inside(route, i))
        {
            return false;
        }

        route[i] = jump ? route[i] with { Jump = true } : route[i] with { Jump = false, Standing = false, Sprint = false, RunUp = 0f };
        return true;
    }

    public static bool SetStanding(List<RoutePoint> route, int i, bool standing)
    {
        if (!Inside(route, i) || !route[i].Jump)
        {
            return false;
        }

        route[i] = route[i] with { Standing = standing, Sprint = standing ? false : route[i].Sprint, RunUp = standing ? 0f : route[i].RunUp };
        return true;
    }

    public static bool SetSprint(List<RoutePoint> route, int i, bool sprint)
    {
        if (!Inside(route, i) || !route[i].Jump)
        {
            return false;
        }

        route[i] = route[i] with { Sprint = sprint, Standing = sprint ? false : route[i].Standing, RunUp = sprint ? 0f : route[i].RunUp };
        return true;
    }

    /// <summary>Walk from point <paramref name="i"/> to the next one, or run.</summary>
    public static bool SetWalk(List<RoutePoint> route, int i, bool walk)
    {
        if (!Inside(route, i))
        {
            return false;
        }

        route[i] = route[i] with { Walk = walk };
        return true;
    }

    /// <param name="runUp">Yalms of run-up before the jump, 0 for none.</param>
    public static bool SetRunUp(List<RoutePoint> route, int i, float runUp)
    {
        if (!Inside(route, i) || RunUpProblem(route[i] with { RunUp = runUp }) is not null)
        {
            return false;
        }

        var on = runUp > 0;
        route[i] = route[i] with { RunUp = runUp, Standing = on ? false : route[i].Standing, Sprint = on ? false : route[i].Sprint };
        return true;
    }

    /// <summary>Why the run-up of <paramref name="point"/> cannot be replayed, or null when it can (or there is none).</summary>
    public static string? RunUpProblem(RoutePoint point) =>
        point.RunUp < 0 || point.RunUp > MaxRunUp ? $"its run-up must be between 0 and {MaxRunUp:0.00}y"
        : point.RunUp > 0 && !point.Jump ? "it has a run-up but is not a jump"
        : null;

    /// <summary>
    /// Jump points with no landing point after them: the last point, or followed by another jump. The replay lands
    /// anywhere and jumps again at once (vista 35 edited on 21/12/2026: a deleted landing, a fall of 2y).
    /// </summary>
    public static IReadOnlyList<int> JumpsWithoutLanding(IReadOnlyList<RoutePoint> route)
    {
        var found = new List<int>();
        for (var i = 0; i < route.Count; i++)
        {
            if (route[i].Jump && (i == route.Count - 1 || route[i + 1].Jump))
            {
                found.Add(i);
            }
        }

        return found;
    }

    private static bool Inside(List<RoutePoint> route, int i) => i >= 0 && i < route.Count;
}
