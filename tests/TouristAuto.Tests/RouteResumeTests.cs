using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>Where a jump puzzle goes on after a fall, and how many times.</summary>
public class RouteResumeTests
{
    private static RoutePoint Walk(float x, float y = 0) => new(new Vector3(x, y, 0), false);

    private static RoutePoint Running(float x, float y = 0) => new(new Vector3(x, y, 0), true);

    private static RoutePoint Standing(float x, float y = 0) => new(new Vector3(x, y, 0), true, Standing: true);

    private static RoutePoint RunUp(float x, float y = 0) => new(new Vector3(x, y, 0), true, RunUp: 0.05f);

    [Fact]
    public void A_takeoff_where_the_player_stops_is_a_good_start()
    {
        Assert.True(RouteResume.CanStartFrom([Walk(0), Standing(5), Walk(8)], 1));
        Assert.True(RouteResume.CanStartFrom([Walk(0), RunUp(5), Walk(8)], 1));
    }

    [Fact]
    public void A_takeoff_crossed_running_is_not() => Assert.False(RouteResume.CanStartFrom([Walk(0), Running(5), Walk(8)], 1));

    [Theory]
    [InlineData(4.1f, false)] // 0.9y of run before the jump
    [InlineData(3.9f, true)] // 1.1y
    public void A_walking_point_needs_room_before_a_running_jump(float x, bool expected) =>
        Assert.Equal(expected, RouteResume.CanStartFrom([Walk(0), Walk(x), Running(5), Walk(8)], 1));

    [Fact]
    public void The_room_is_measured_along_the_points() =>
        Assert.True(RouteResume.CanStartFrom([Walk(-9), Walk(0), new RoutePoint(new Vector3(0.6f, 0, 0), false), new RoutePoint(new Vector3(0, 0, 0.1f), true), Walk(3)], 1));

    [Fact]
    public void A_walking_point_right_before_a_stop_is_a_good_start() =>
        Assert.True(RouteResume.CanStartFrom([Walk(0), Walk(4.9f), Standing(5), Walk(8)], 1));

    [Fact]
    public void After_the_last_jump_any_point_is() => Assert.True(RouteResume.CanStartFrom([Walk(0), Running(5), Walk(8)], 2));

    [Fact]
    public void The_first_point_always_is() => Assert.True(RouteResume.CanStartFrom([Running(0), Walk(3)], 0));

    [Fact]
    public void Candidates_go_from_the_farthest_reached_backwards()
    {
        RoutePoint[] route = [Walk(0), Standing(2), Walk(4), Running(4.5f), Walk(7), Standing(9), Walk(11)];

        Assert.Equal([4, 1, 0], RouteResume.Candidates(route, reached: 5, new Vector3(5, 0, 0)));
        Assert.Equal([0], RouteResume.Candidates(route, reached: 1, new Vector3(5, 0, 0)));
        Assert.Empty(RouteResume.Candidates(route, reached: 0, new Vector3(5, 0, 0)));
    }

    [Fact]
    public void Candidates_are_near_the_player()
    {
        RoutePoint[] route = [Walk(0), Walk(31), Walk(40, 11), Walk(40, 9)];

        Assert.Equal([3, 1], RouteResume.Candidates(route, reached: 4, new Vector3(40, 0, 0)));
    }

    [Fact]
    public void On_a_point_means_near_it_and_at_its_height()
    {
        Assert.True(RouteResume.IsOn(new Vector3(0.9f, 0.7f, 0), Vector3.Zero));
        Assert.False(RouteResume.IsOn(new Vector3(1.1f, 0, 0), Vector3.Zero));
        Assert.False(RouteResume.IsOn(new Vector3(0, -0.9f, 0), Vector3.Zero));
    }

    [Fact]
    public void At_the_foot_of_a_ledge_the_player_is_not_already_on_its_point()
    {
        Assert.True(RouteResume.IsAlreadyOn(new Vector3(0.9f, 0.2f, 0), Vector3.Zero));
        Assert.False(RouteResume.IsAlreadyOn(new Vector3(0.5f, -0.7f, 0), Vector3.Zero));
        Assert.False(RouteResume.IsAlreadyOn(new Vector3(1.1f, 0, 0), Vector3.Zero));
    }

    private static readonly Vector3 From = Vector3.Zero;
    private static readonly Vector3 To = new(10, 2, 0);

    [Fact]
    public void A_path_up_to_the_point_is_good() =>
        Assert.Null(RouteResume.PathProblem([From, new(5, 1, 3), new(9.8f, 1.9f, 0), To], From, To));

    [Fact]
    public void A_path_that_stops_short_is_refused_although_it_ends_on_the_point() =>
        Assert.Equal("unreachable", RouteResume.PathProblem([From, new(5, 0, 0), new(8, 0, 0), To], From, To));

    [Fact]
    public void A_path_that_stops_under_the_point_is_refused() =>
        Assert.Equal("unreachable", RouteResume.PathProblem([From, new(10, 1.1f, 0), To], From, To));

    [Fact]
    public void A_path_that_starts_elsewhere_is_refused() =>
        Assert.Equal("path not from the player", RouteResume.PathProblem([new(0.6f, 0, 0), To, To], From, To));

    [Fact]
    public void No_path_is_refused()
    {
        Assert.Equal("no path", RouteResume.PathProblem([], From, To));
        Assert.Equal("no path", RouteResume.PathProblem([To], From, To));
    }

    [Fact]
    public void A_path_with_a_sheer_climb_or_drop_is_refused()
    {
        var up = new Vector3(5, 20, 0);
        Assert.Equal("not walkable", RouteResume.PathProblem([From, new(5, 0, 0), up, up], From, up));
        Assert.Equal("not walkable", RouteResume.PathProblem([up, new(5, 0, 0), From, From], up, From));
    }

    [Fact]
    public void A_steep_street_is_walkable()
    {
        var top = new Vector3(10, 10, 0);
        Assert.Null(RouteResume.PathProblem([From, top, top], From, top));
    }

    [Fact]
    public void A_long_walk_is_refused()
    {
        var far = new Vector3(20, 0, 0);
        Assert.Equal("too far on foot", RouteResume.PathProblem([From, new(0, 0, 25), new(20, 0, 25), far, far], From, far));
        Assert.Null(RouteResume.PathProblem([From, new(0, 0, 15), new(20, 0, 15), far, far], From, far));
    }

    [Fact]
    public void The_failed_jump_is_the_last_takeoff_even_when_points_after_it_were_passed_in_the_air()
    {
        RoutePoint[] route = [Walk(0), Standing(2), Walk(4), Walk(5), Running(8), Walk(11)];

        Assert.Equal(new Vector3(2, 0, 0), RouteResume.LastTakeoff(route, 2));
        Assert.Equal(new Vector3(2, 0, 0), RouteResume.LastTakeoff(route, 4));
        Assert.Equal(new Vector3(8, 0, 0), RouteResume.LastTakeoff(route, 5));
        Assert.Null(RouteResume.LastTakeoff(route, 1));
    }

    [Fact]
    public void Three_retries_then_no_more()
    {
        var budget = new RetryBudget();

        Assert.Equal(RetryPlan.Nearest, budget.Next(new Vector3(1, 0, 0)));
        Assert.Equal(RetryPlan.Nearest, budget.Next(new Vector3(2, 0, 0)));
        Assert.Equal(RetryPlan.Nearest, budget.Next(new Vector3(3, 0, 0)));
        Assert.Equal(3, budget.Used);
        Assert.Equal(RetryPlan.GiveUp, budget.Next(new Vector3(4, 0, 0)));
        Assert.Equal(3, budget.Used);
    }

    [Fact]
    public void The_same_jump_again_goes_back_to_the_start()
    {
        var budget = new RetryBudget();

        Assert.Equal(RetryPlan.Nearest, budget.Next(new Vector3(1, 0, 0)));
        Assert.Equal(RetryPlan.Nearest, budget.Next(new Vector3(2, 0, 0)));
        Assert.Equal(RetryPlan.FromStart, budget.Next(new Vector3(1, 0, 0)));
    }

    [Fact]
    public void Failing_twice_before_any_jump_goes_back_to_the_start()
    {
        var budget = new RetryBudget();

        Assert.Equal(RetryPlan.Nearest, budget.Next(null));
        Assert.Equal(RetryPlan.FromStart, budget.Next(null));
    }

    [Fact]
    public void A_new_trip_starts_with_all_its_retries()
    {
        var budget = new RetryBudget();
        budget.Next(Vector3.Zero);
        budget.Next(Vector3.Zero);
        budget.Reset();

        Assert.Equal(0, budget.Used);
        Assert.Equal(RetryPlan.Nearest, budget.Next(Vector3.Zero));
    }
}
