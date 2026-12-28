using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>Zones read from the game files, feet measured in game on 26/12/2026.</summary>
public class VistaZoneTests
{
    private static readonly VistaZone Lethe = new(new(511.612f, 171.196f, -284.598f), Vector3.One, 0, ZoneShape.Box); // #283
    private static readonly VistaZone Cabins = new(new(-154.40f, -14.015f, 552.34f), Vector3.One, 0, ZoneShape.Box); // #299
    private static readonly VistaZone Kelk = new(new(-49.56f, 2.66f, -7.09f), new(0.96f, 1.66f, 1.00f), 0, ZoneShape.Box); // #232
    private static readonly VistaZone DomaCastle = new(new(-327.712f, 95.2907f, -753.873f), new(8.6187f, 1f, 0.6936f), 0.8657f, ZoneShape.Box); // #179
    private static readonly VistaZone Pillar = new(new(10, 5, 10), new(2, 1, 2), 0, ZoneShape.Cylinder);

    [Fact]
    public void Feet_just_above_the_bottom_are_inside() => // logged by the game
        Assert.True(Cabins.Contains(Cabins.Center + new Vector3(0.03f, -0.99f, -0.44f)));

    [Theory]
    [InlineData(511.09796f, 170.18077f, -284.20844f)]
    [InlineData(511.48294f, 170.13632f, -283.92856f)]
    public void Feet_just_below_the_bottom_are_outside(float x, float y, float z) // refused by the game, twice
    {
        var feet = new Vector3(x, y, z);
        Assert.False(Lethe.Contains(feet));
        Assert.EndsWith("too low", Lethe.Problem(feet));
    }

    [Fact]
    public void A_tall_zone_accepts_lower_feet() => // logged by the game, 1.33y from the centre
        Assert.True(Kelk.Contains(Kelk.Center + new Vector3(0.4f, -1.14f, 0.55f)));

    [Fact]
    public void The_zone_is_rotated()
    {
        // Corrected position of vista 179 (alydev): along the long side with this rotation, beside the short one with the opposite.
        var spot = new Vector3(-325.8019f, 94.82681f, -755.7113f);
        Assert.True(DomaCastle.Contains(spot));
        Assert.False((DomaCastle with { Yaw = -DomaCastle.Yaw }).Contains(spot));
    }

    [Fact]
    public void A_cylinder_has_no_corners()
    {
        Assert.True(Pillar.Contains(new(11.9f, 5, 10)));
        Assert.False(Pillar.Contains(new(11.7f, 5, 11.7f)));
        Assert.True((Pillar with { Shape = ZoneShape.Box }).Contains(new(11.7f, 5, 11.7f)));
        Assert.False(Pillar.Contains(new(10, 6.1f, 10)));
    }

    [Fact]
    public void The_margin_is_the_distance_to_the_nearest_side()
    {
        Assert.Equal(0.25f, Lethe.Margin(Lethe.Center + new Vector3(0.1f, -0.75f, 0.2f)), 3);
        Assert.Equal(0.5f, Pillar.Margin(new(11.5f, 5, 10)), 3);
        Assert.Equal(-5f, Lethe.Margin(Lethe.Center + new Vector3(4f, 0, 5f)), 3); // 3 and 4 beyond the sides
    }

    [Theory]
    [InlineData(0, 0, 0, null)]
    [InlineData(0, -1.02f, 0, "0.02y too low")]
    [InlineData(0, 3.5f, 0, "2.5y too high")]
    [InlineData(1.3f, 0, 0, "0.30y beside it")]
    [InlineData(4f, 21f, 5f, "20.0y too high and 5.0y beside it")]
    public void The_problem_is_told_in_words(float x, float y, float z, string? expected) =>
        Assert.Equal(expected, Lethe.Problem(Lethe.Center + new Vector3(x, y, z)));
}
