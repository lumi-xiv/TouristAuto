using System.Collections.Generic;
using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class RouteEditTests
{
    private static List<RoutePoint> Route() =>
    [
        new(new Vector3(0, 0, 0), false),
        new(new Vector3(1, 0, 0), true, Standing: true),
        new(new Vector3(2, 1, 0), false),
        new(new Vector3(3, 1, 0), true, Sprint: true),
        new(new Vector3(6, 1, 0), false),
    ];

    [Fact] // vista 206: the game's point is 1y above the ground
    public void The_last_point_goes_onto_the_goal_and_stays_on_the_ground()
    {
        var route = Route();
        Assert.True(RouteEdit.EndOn(route, new Vector3(6.2f, 2, 0.1f), RouteEdit.SnapReach));
        Assert.Equal(new RoutePoint(new Vector3(6.2f, 1, 0.1f), false), route[4]);
    }

    [Theory]
    [InlineData(6f, 1f)] // already there
    [InlineData(7f, 1f)] // too far: the route ends beside it on purpose
    [InlineData(6.2f, 5f)] // on another level
    public void The_last_point_stays_where_it_is(float x, float y)
    {
        var route = Route();
        Assert.False(RouteEdit.EndOn(route, new Vector3(x, y, 0), RouteEdit.SnapReach));
        Assert.Equal(Route(), route);
    }

    [Fact]
    public void A_takeoff_at_the_end_is_not_moved()
    {
        var route = Route().GetRange(0, 4);
        Assert.False(RouteEdit.EndOn(route, new Vector3(3.2f, 1, 0), RouteEdit.SnapReach));
    }

    [Fact]
    public void Unticking_jump_also_unticks_standing_and_sprint()
    {
        var route = Route();

        Assert.True(RouteEdit.SetJump(route, 1, false));
        Assert.True(RouteEdit.SetJump(route, 3, false));

        Assert.Equal(new RoutePoint(new Vector3(1, 0, 0), false), route[1]);
        Assert.Equal(new RoutePoint(new Vector3(3, 1, 0), false), route[3]);
    }

    [Fact]
    public void Standing_and_sprint_need_a_jump_point()
    {
        var route = Route();
        var before = route[2];

        Assert.False(RouteEdit.SetStanding(route, 2, true));
        Assert.False(RouteEdit.SetSprint(route, 2, true));

        Assert.Equal(before, route[2]);
    }

    [Fact]
    public void Standing_and_sprint_exclude_each_other()
    {
        var route = Route();

        Assert.True(RouteEdit.SetSprint(route, 1, true));
        Assert.True(route[1].Sprint);
        Assert.False(route[1].Standing);

        Assert.True(RouteEdit.SetStanding(route, 3, true));
        Assert.True(route[3].Standing);
        Assert.False(route[3].Sprint);
    }

    [Fact]
    public void Insert_after_puts_a_walking_point_at_the_given_position()
    {
        var route = Route();
        var at = new Vector3(1.5f, 0.5f, 0);

        var inserted = RouteEdit.InsertAfter(route, 1, at);

        Assert.Equal(2, inserted);
        Assert.Equal(6, route.Count);
        Assert.Equal(new RoutePoint(at, false), route[2]);
        Assert.Equal(new Vector3(2, 1, 0), route[3].At);
    }

    [Fact]
    public void Deleting_the_last_point_selects_the_previous_one()
    {
        var route = Route();

        Assert.True(RouteEdit.Delete(route, 4, out var selection));

        Assert.Equal(3, selection);
        Assert.Equal(4, route.Count);
    }

    [Fact]
    public void Deleting_a_middle_point_selects_the_next_one()
    {
        var route = Route();

        Assert.True(RouteEdit.Delete(route, 2, out var selection));

        Assert.Equal(2, selection);
        Assert.Equal(new Vector3(3, 1, 0), route[selection].At);
    }

    [Fact]
    public void The_only_point_cannot_be_deleted()
    {
        List<RoutePoint> route = [new(new Vector3(0, 0, 0), false)];

        Assert.False(RouteEdit.Delete(route, 0, out var selection));

        Assert.Single(route);
        Assert.Equal(0, selection);
    }

    [Fact]
    public void Move_to_keeps_the_jump_flags()
    {
        var route = Route();
        var to = new Vector3(1.2f, 0.1f, -0.3f);

        Assert.True(RouteEdit.MoveTo(route, 1, to));

        Assert.Equal(new RoutePoint(to, true, Standing: true), route[1]);
    }

    [Fact]
    public void A_route_where_each_jump_has_its_landing_has_no_warning()
    {
        Assert.Empty(RouteEdit.JumpsWithoutLanding(Route()));
    }

    [Fact]
    public void A_jump_followed_by_another_jump_has_no_landing()
    {
        // Vista 35 edited on 21/12/2026 21:45: the landing of jump 15 deleted, jump 16 left at once and fell.
        var route = Route();
        route.RemoveAt(2);

        Assert.Equal([1], RouteEdit.JumpsWithoutLanding(route));
    }

    [Fact]
    public void A_jump_on_the_last_point_has_no_landing()
    {
        var route = Route();
        route.RemoveAt(4);

        Assert.Equal([3], RouteEdit.JumpsWithoutLanding(route));
    }

    [Fact]
    public void An_index_outside_the_route_is_refused()
    {
        var route = Route();

        Assert.False(RouteEdit.MoveTo(route, 5, Vector3.Zero));
        Assert.False(RouteEdit.SetJump(route, -1, true));
        Assert.False(RouteEdit.Delete(route, 5, out _));
        Assert.Equal(5, route.Count);
    }
}
