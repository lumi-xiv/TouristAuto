using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class ZoneSpotTests
{
    private static readonly VistaZone Cube = new(new(100, 11, 100), Vector3.One, 0, ZoneShape.Box);

    private static Func<Vector2, float?> Flat(float height) => _ => height;

    [Fact]
    public void On_the_slope_of_vista_283_a_higher_place_is_found()
    {
        // The ground rises towards -x and -z; the two spots chosen by MappingTheRealm were 2 and 6 cm too low.
        var feet = new Vector3(100.5f, 9.95f, 100.5f);
        float? Slope(Vector2 at) => 9.95f - 0.1f * (at.X - 100.5f) - 0.1f * (at.Y - 100.5f);

        var spot = ZoneSpot.Choose(Cube, feet, Slope);

        Assert.NotNull(spot);
        Assert.True(Cube.Margin(spot.Value) >= ZoneSpot.SafeMargin);
        Assert.Equal(Slope(new(spot.Value.X, spot.Value.Z))!.Value, spot.Value.Y, 3);
    }

    [Fact]
    public void On_flat_ground_the_nearest_safe_place_is_enough()
    {
        var spot = ZoneSpot.Choose(Cube, new(102, 10.5f, 100), Flat(10.5f));

        Assert.NotNull(spot);
        Assert.InRange(spot.Value.X, 100.5f, 100.71f); // 0.3 y inside the side it comes from
        Assert.InRange(spot.Value.Z, 99.8f, 100.2f);
    }

    [Fact]
    public void A_gap_on_the_way_is_not_crossed()
    {
        float? Gap(Vector2 at) => at.X is > 101.1f and < 101.7f ? null : 10.5f;
        Assert.Null(ZoneSpot.Choose(Cube, new(102, 10.5f, 100), Gap));
    }

    [Fact]
    public void From_the_very_edge_of_a_ledge_the_first_step_is_taken()
    {
        // Vista 39, 26/12/2026: standing on the edge, nothing right under the middle of the feet, 0.32y beside the zone.
        var ledge = new VistaZone(new(97.9296f, 3.56932f, -75.1908f), new(0.26f, 0.55f, 0.26f), 0, ZoneShape.Box);
        var feet = new Vector3(97.497f, 3.540f, -74.790f);
        float? Top(Vector2 at) => Vector2.Distance(at, new(feet.X, feet.Z)) < 0.3f ? null : 3.5f;

        var spot = ZoneSpot.Choose(ledge, feet, Top);

        Assert.NotNull(spot);
        Assert.True(ledge.Margin(spot.Value) >= ZoneSpot.SafeMargin);
    }

    [Fact]
    public void A_wide_gap_right_at_the_feet_is_not_crossed()
    {
        float? Gap(Vector2 at) => at.X > 101.2f ? null : 10.5f;
        Assert.Null(ZoneSpot.Choose(Cube, new(102, 10.5f, 100), Gap));
    }

    [Fact]
    public void A_ledge_is_not_climbed()
    {
        float? Ledge(Vector2 at) => at.X < 101.2f ? 11f : 10.4f;
        Assert.Null(ZoneSpot.Choose(Cube, new(102, 10.4f, 100), Ledge));
    }

    [Fact]
    public void The_step_of_vista_1_is_climbed()
    {
        // Barracuda Piers, 26/12/2026: the vista is on a step 0.40y high, the trip ended at its foot, 0.18y beside the zone.
        // The place chosen first was at the foot too, right on the edge of the zone: wrong way.
        var piers = new VistaZone(new(-83.4304f, 42.3934f, -171.2014f), new(0.4343f, 4.5983f, 0.694f), -0.5553f, ZoneShape.Box);
        var feet = new Vector3(-83.185f, 41.994f, -170.433f);
        float? Step(Vector2 at) => at.Y < -170.6f ? 42.3934f : 41.994f;

        var spot = ZoneSpot.Choose(piers, feet, Step);

        Assert.NotNull(spot);
        Assert.Equal(42.3934f, spot.Value.Y, 3);
        Assert.True(piers.Margin(spot.Value) >= 0.25f, $"{piers.Margin(spot.Value)}");
    }

    [Theory]
    [InlineData(-83.259f, -170.559f)]
    [InlineData(-83.253f, -170.537f)]
    [InlineData(-83.320f, -170.626f)]
    public void The_player_goes_straight_towards_the_vista(float x, float z)
    {
        // Barracuda Piers again: the nearest place was 20 degrees to the left of the vista, an odd turn to look at.
        var piers = new VistaZone(new(-83.4304f, 42.3934f, -171.2014f), new(0.4343f, 4.5983f, 0.694f), -0.5553f, ZoneShape.Box);
        var feet = new Vector3(x, 41.994f, z);

        var spot = ZoneSpot.Choose(piers, feet, at => at.Y < -170.65f ? 42.3934f : 41.994f);

        Assert.NotNull(spot);
        Assert.InRange(Angle(spot.Value - feet, piers.Center - feet), 0, 8);

        static float Angle(Vector3 a, Vector3 b) =>
            float.RadiansToDegrees(MathF.Acos(Vector2.Dot(Vector2.Normalize(new(a.X, a.Z)), Vector2.Normalize(new(b.X, b.Z)))));
    }

    [Fact]
    public void A_place_right_on_the_edge_is_worth_nothing()
    {
        // The walk ends within 0.1y of the place. In a rotated zone, rounding puts some edges a hair inside.
        for (var yaw = 0.1f; yaw < 1.5f; yaw += 0.1f)
        {
            var zone = Cube with { Yaw = yaw };
            float? OnlyTheEdge(Vector2 at) => zone.Margin(new(at.X, 11, at.Y)) < 0.04f ? 10.5f : null;
            Assert.Null(ZoneSpot.Choose(zone, new(102, 10.5f, 100), OnlyTheEdge));
        }
    }

    [Fact]
    public void Without_ground_there_is_no_place() => Assert.Null(ZoneSpot.Choose(Cube, new(100, 10.5f, 100), _ => null));

    [Fact]
    public void Ground_too_low_everywhere_gives_no_place() => // vista on a shelf, player at its foot
        Assert.Null(ZoneSpot.Choose(Cube, new(100, 9.8f, 100), Flat(9.8f)));

    [Fact]
    public void Far_from_the_zone_nothing_is_tried() => Assert.Null(ZoneSpot.Choose(Cube, new(110, 10.5f, 100), Flat(10.5f)));

    [Fact]
    public void In_a_very_narrow_zone_the_middle_is_taken()
    {
        var plank = Cube with { HalfSize = new(0.15f, 1, 1), Yaw = 0.6f };
        var spot = ZoneSpot.Choose(plank, new(101, 10.5f, 100), Flat(10.5f));

        Assert.NotNull(spot);
        Assert.True(plank.Margin(spot.Value) > 0.1f);
    }

    [Fact]
    public void A_place_that_could_not_be_reached_is_left_out()
    {
        var feet = new Vector3(102, 10.5f, 100);
        var first = ZoneSpot.Choose(Cube, feet, Flat(10.5f));
        var second = ZoneSpot.Choose(Cube, feet, Flat(10.5f), first);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.True(Vector3.Distance(first.Value, second.Value) >= 0.3f);
    }
}
