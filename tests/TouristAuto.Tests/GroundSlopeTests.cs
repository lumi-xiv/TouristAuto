using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class GroundSlopeTests
{
    private static readonly Vector3 A = new(0, 5, 0);
    private static readonly Vector3 B = new(1, 5, 0);

    /// <summary>A triangle that rises by <paramref name="rise"/> over 1 yalm.</summary>
    private static bool Walkable(float rise, Vector3 normal = default) => GroundSlope.IsWalkable(normal, A, B, new Vector3(0, 5 + rise, 1));

    [Theory]
    [InlineData(0f, true)]
    [InlineData(1f, true)] // 45 degrees
    [InlineData(1.5f, false)] // 56 degrees
    [InlineData(20f, false)]
    public void Without_a_normal_the_triangle_tells(float rise, bool expected) => Assert.Equal(expected, Walkable(rise));

    [Fact]
    public void The_order_of_the_corners_does_not_matter() => Assert.True(GroundSlope.IsWalkable(default, B, A, new(0, 5, 1)));

    [Fact]
    public void A_normal_given_by_the_game_is_used()
    {
        Assert.False(Walkable(0, Vector3.UnitX));
        Assert.True(Walkable(20, Vector3.UnitY));
    }

    [Fact]
    public void Without_both_the_place_is_kept() => Assert.True(GroundSlope.IsWalkable(default, default, default, default));
}
