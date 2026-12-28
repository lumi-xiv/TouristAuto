using System.Collections.Generic;

namespace TouristAuto.Routes;

/// <summary>What a point of a route is, for its colour on screen.</summary>
public enum PointKind
{
    /// <summary>A walking point (small grey dot).</summary>
    Walk,

    /// <summary>The takeoff of a running jump (red).</summary>
    Takeoff,

    /// <summary>The takeoff of a jump made from standing still (orange).</summary>
    StandingTakeoff,

    /// <summary>The takeoff of a jump made sprinting (blue).</summary>
    SprintTakeoff,

    /// <summary>The takeoff of a jump after a short run-up (purple).</summary>
    RunUpTakeoff,

    /// <summary>Where a jump lands (green).</summary>
    Landing,
}

public static class PointStyle
{
    /// <summary>The kind of point <paramref name="index"/>. A landing that is also a takeoff shows as a takeoff.</summary>
    public static PointKind Of(IReadOnlyList<RoutePoint> route, int index)
    {
        var point = route[index];
        if (point.Jump)
        {
            return point.Standing ? PointKind.StandingTakeoff
                : point.Sprint ? PointKind.SprintTakeoff
                : point.RunUp > 0 ? PointKind.RunUpTakeoff
                : PointKind.Takeoff;
        }

        return index > 0 && route[index - 1].Jump ? PointKind.Landing : PointKind.Walk;
    }

    /// <summary>The segment from point <paramref name="index"/> to the next one is a jump (drawn in yellow).</summary>
    public static bool IsJumpSegment(IReadOnlyList<RoutePoint> route, int index) => route[index].Jump;
}
