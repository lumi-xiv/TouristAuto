using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>
/// A jump that lands past its recorded landing: the next leg starts at the first point still ahead of the player, never
/// walking back to the points already passed. Vista 168, 21/12/2026 23:35:39: the run-up jump landed 0.69y past its
/// landing, level with the next takeoff; vnavmesh turned back to the landing and the jump fired at that very moment,
/// straight back (299 degrees for a jump at 86), and the player fell.
/// </summary>
public class LandingPastPointsTests
{
    private const float Reach = 0.35f;

    private static RoutePoint P(float x, float y = 0, float z = 0) => new(new Vector3(x, y, z), false);

    private static RoutePoint Run(float x, float y = 0, float z = 0) => new(new Vector3(x, y, z), true);

    private static RoutePoint Standing(float x) => new(new Vector3(x, 0, 0), true, Standing: true);

    // 0 takeoff, 1 landing, 2 a few centimetres off it, 3 running takeoff 0.5y further, 4 landing 1.8y higher, 5 walk.
    private static RoutePoint[] Route() =>
        [Run(0), P(2.6f), P(2.65f, 0, -0.05f), Run(3.1f), P(5.8f, 1.8f), P(6.3f, 1.8f)];

    [Fact]
    public void Landed_on_the_next_takeoff_the_leg_goes_on_to_its_landing()
    {
        var route = Route();
        var landed = new Vector3(3.2f, 0, -0.3f); // 0.32y from the takeoff, past it

        var waypoints = RouteLegs.WaypointsAfterLanding(route, 1, landed, Reach);

        Assert.Equal(route[4].At, waypoints[0]);
        Assert.DoesNotContain(route[1].At, waypoints);
        Assert.DoesNotContain(route[3].At, waypoints);
    }

    [Fact]
    public void Landed_between_the_landing_and_the_takeoff_the_leg_goes_on_to_the_takeoff()
    {
        var route = Route();

        var waypoints = RouteLegs.WaypointsAfterLanding(route, 1, new Vector3(2.8f, 0, 0), Reach);

        Assert.Equal(route[3].At, waypoints[0]);
    }

    [Fact]
    public void A_takeoff_out_of_reach_is_walked_to_even_when_passed()
    {
        var route = Route();

        // Past the takeoff but 0.5y to its side: the route player does not jump from there.
        var waypoints = RouteLegs.WaypointsAfterLanding(route, 1, new Vector3(3.2f, 0, -0.5f), Reach);

        Assert.Equal(route[3].At, waypoints[0]);
    }

    [Fact]
    public void Landed_short_the_whole_leg_is_walked()
    {
        var route = Route();

        Assert.Equal(RouteLegs.Waypoints(route, 1), RouteLegs.WaypointsAfterLanding(route, 1, new Vector3(2.3f, 0, 0), Reach));
    }

    [Fact]
    public void Landed_past_a_landing_whose_next_jump_turns_back_the_player_walks_back()
    {
        // The tower climbs in zigzag: land, turn round, jump the other way (vista 168, points 23 to 25).
        RoutePoint[] route = [Run(0), P(1.5f), Run(1.15f), P(-1f, 1.8f)];

        var waypoints = RouteLegs.WaypointsAfterLanding(route, 1, new Vector3(1.8f, 0, 0), Reach);

        Assert.Equal(RouteLegs.Waypoints(route, 1), waypoints);
    }

    [Fact]
    public void A_standing_takeoff_is_never_skipped()
    {
        RoutePoint[] route = [Run(0), P(2.6f), Standing(3.1f), P(4.5f, 1.5f)];

        var waypoints = RouteLegs.WaypointsAfterLanding(route, 1, new Vector3(3.2f, 0, 0), Reach);

        Assert.Equal([route[2].At], waypoints);
    }
}
