using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class DriverGoalTests
{
    private static readonly Vector3 Vista = new(796.138f, 73.41f, -27.545f);

    private static bool Accepts(DriverGoal goal, Vector3 point) => Vector3.Distance(goal.Center, point) <= goal.Radius;

    [Theory]
    [InlineData(0.2f)] // #034, #035: the ground is a little above the vista point
    [InlineData(0f)]
    [InlineData(-0.5f)] // #214
    [InlineData(-1f)] // #300
    [InlineData(-1.4f)] // #168, the lowest measured so far
    public void Ground_around_the_vista_point_is_accepted(float height)
    {
        var goal = DriverGoal.ForVista(Vista);
        Assert.True(Accepts(goal, Vista + new Vector3(0.5f, height, 0)));
        Assert.True(Accepts(goal, Vista + new Vector3(0, height, -0.5f)));
    }

    [Fact]
    public void The_first_eighty_vistas_are_right_on_the_ground()
    {
        // #001: on a step 0.40y high. Its foot was as good a goal as the step; it must be a last resort (outer 0.25y).
        var point = new Vector3(-83.4304f, 42.3934f, -171.2014f);
        var goal = DriverGoal.ForVista(point, onGround: true);

        Assert.Equal(point, goal.Center);
        Assert.True(Vector3.Distance(goal.Center, new(-83.185f, 41.994f, -170.433f)) > goal.Radius - 0.25f);
        Assert.True(Accepts(goal, point + new Vector3(0.4f, -0.86f, 0))); // #031, the lowest known
    }

    [Fact]
    public void Nothing_accepted_is_too_far_for_the_emote() =>
        Assert.True(DriverGoal.ForVista(Vista).Radius <= SpotCheck.MaxEmoteDistance);

    [Fact]
    public void The_edge_chosen_at_Fort_Jobb_is_no_longer_preferred()
    {
        // 26/12/2026: came down beside it, twice. Points in the outer 0.25 yalm are taken only when there is no other.
        var goal = DriverGoal.ForVista(Vista);
        Assert.True(Vector3.Distance(goal.Center, new Vector3(795.4219f, 72.89461f, -26.875f)) > goal.Radius - 0.25f);
    }

    [Fact]
    public void The_first_point_of_a_route_is_already_on_the_ground()
    {
        var goal = DriverGoal.ForRouteStart(Vista);
        Assert.Equal(Vista, goal.Center);
        Assert.True(Accepts(goal, Vista + new Vector3(0.9f, 0, 0)));
    }
}
