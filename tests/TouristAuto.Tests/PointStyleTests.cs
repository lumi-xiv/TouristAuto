using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class PointStyleTests
{
    private static readonly RoutePoint[] Route =
    [
        new(new Vector3(0, 0, 0), false),                  // 0 walk
        new(new Vector3(1, 0, 0), true),                   // 1 running takeoff
        new(new Vector3(2, 1, 0), false),                  // 2 landing
        new(new Vector3(3, 1, 0), true, Standing: true),   // 3 standing takeoff
        new(new Vector3(4, 2, 0), true, Sprint: true),     // 4 landing and sprint takeoff at once
        new(new Vector3(6, 2, 0), false),                  // 5 landing
        new(new Vector3(7, 2, 0), false),                  // 6 walk
    ];

    [Theory]
    [InlineData(0, PointKind.Walk)]
    [InlineData(1, PointKind.Takeoff)]
    [InlineData(2, PointKind.Landing)]
    [InlineData(3, PointKind.StandingTakeoff)]
    [InlineData(4, PointKind.SprintTakeoff)]
    [InlineData(5, PointKind.Landing)]
    [InlineData(6, PointKind.Walk)]
    public void Each_point_has_the_kind_of_its_role(int index, PointKind kind)
    {
        Assert.Equal(kind, PointStyle.Of(Route, index));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    public void A_segment_is_a_jump_when_it_starts_on_a_takeoff(int index, bool jump)
    {
        Assert.Equal(jump, PointStyle.IsJumpSegment(Route, index));
    }
}
