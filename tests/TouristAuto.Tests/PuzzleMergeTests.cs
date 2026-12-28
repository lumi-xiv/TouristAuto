using System.Numerics;
using TouristAuto.Domain;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class PuzzleMergeTests
{
    private static readonly RoutePoint[] Local = [new(new Vector3(5, 0, 0), false), new(new Vector3(6, 0, 0), true)];
    private static readonly RoutePoint[] Shipped = [new(new Vector3(1, 0, 0), false)];

    [Fact]
    public void Without_a_local_route_the_built_in_puzzle_is_kept()
    {
        var builtIn = new JumpPuzzle(new Vector3(1, 2, 3), "guide", Shipped);
        Assert.Same(builtIn, PuzzleMerge.With(builtIn, null));
        Assert.Null(PuzzleMerge.With(null, null));
    }

    [Fact]
    public void A_local_route_without_a_built_in_puzzle_makes_one()
    {
        var merged = PuzzleMerge.With(null, Local);
        Assert.NotNull(merged);
        Assert.Same(Local, merged.Route);
        Assert.Null(merged.Start);
        Assert.Null(merged.Guide);
    }

    [Fact]
    public void A_local_route_replaces_the_built_in_route_and_keeps_the_rest()
    {
        var builtIn = new JumpPuzzle(new Vector3(1, 2, 3), "guide", Shipped) { After = 168 };
        var merged = PuzzleMerge.With(builtIn, Local)!;
        Assert.Same(Local, merged.Route);
        Assert.Equal(new Vector3(1, 2, 3), merged.Start);
        Assert.Equal("guide", merged.Guide);
        Assert.Equal(168, merged.After);
    }
}
