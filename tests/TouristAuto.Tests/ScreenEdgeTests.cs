using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class ScreenEdgeTests
{
    // Screen of 200 x 100 at (1000, 500): centre (1100, 550). With a 10 px margin: x 1010-1190, y 510-590.
    private static readonly Vector2 Origin = new(1000, 500);
    private static readonly Vector2 Size = new(200, 100);

    [Theory]
    [InlineData(1500, 550, 1190, 550)] // far to the right
    [InlineData(200, 550, 1010, 550)] // far to the left
    [InlineData(1100, 5000, 1100, 590)] // below
    [InlineData(1260, 710, 1140, 590)] // diagonal: keeps its direction, stops on the first edge met
    [InlineData(1110, 550, 1190, 550)] // inside (a target behind the camera): pushed out to the edge
    public void Target_is_moved_to_the_edge_in_its_direction(float x, float y, float edgeX, float edgeY)
    {
        var edge = ScreenEdge.Towards(new Vector2(x, y), Origin, Size, 10f);

        Assert.Equal(edgeX, edge.X, 0.01f);
        Assert.Equal(edgeY, edge.Y, 0.01f);
    }

    [Fact]
    public void Target_at_the_centre_goes_to_the_bottom()
    {
        var edge = ScreenEdge.Towards(new Vector2(1100, 550), Origin, Size, 10f);

        Assert.Equal(new Vector2(1100, 590), edge);
    }
}
