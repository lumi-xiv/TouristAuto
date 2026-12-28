using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class RouteNamingTests
{
    private static readonly RoutePoint Walked = new(new Vector3(1, 0, 0), false);
    private static readonly RoutePoint Jumped = new(new Vector3(2, 0, 0), true);

    [Fact]
    public void A_route_without_a_jump_is_not_a_jump_puzzle()
    {
        Assert.False(RouteNaming.IsJumpPuzzle([Walked, Walked]));
        Assert.Equal("route", RouteNaming.Of([Walked, Walked]));
        Assert.Equal("Route", RouteNaming.Title([Walked, Walked]));
    }

    [Fact]
    public void A_few_jumps_do_not_make_a_jump_puzzle()
    {
        // The Rotunda (#205) is one jump down, #206 has three.
        Assert.False(RouteNaming.IsJumpPuzzle([Walked, Jumped, Walked]));
        Assert.False(RouteNaming.IsJumpPuzzle([Jumped, Jumped, Jumped, Walked]));
        Assert.Equal("route", RouteNaming.Of([Jumped, Jumped, Jumped, Walked]));
    }

    [Fact]
    public void Four_jumps_make_a_jump_puzzle()
    {
        Assert.True(RouteNaming.IsJumpPuzzle([Jumped, Jumped, Jumped, Jumped, Walked]));
        Assert.Equal("jump puzzle", RouteNaming.Of([Jumped, Jumped, Jumped, Jumped, Walked]));
        Assert.Equal("Jump puzzle", RouteNaming.Title([Jumped, Jumped, Jumped, Jumped, Walked]));
    }

    [Fact]
    public void The_end_of_another_puzzle_is_one_whatever_its_jumps()
    {
        // #195 starts on the roof where #168 ends.
        Assert.True(RouteNaming.IsJumpPuzzle([Walked, Jumped, Walked], follows: true));
        Assert.Equal("Jump puzzle", RouteNaming.Title([Walked, Jumped, Walked], follows: true));
    }

    [Fact]
    public void A_puzzle_whose_route_is_not_recorded_yet_stays_a_jump_puzzle() => Assert.True(RouteNaming.IsJumpPuzzle(null));
}
