using System.Collections.Generic;
using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>
/// Stopping on a takeoff point when the one who walks cannot be told how close to stop (MappingTheRealm answering for
/// vnavmesh, 01/01/2027: stops 0.25y short, 4 falls in a "Run all").
/// </summary>
public class StopAimTests
{
    private const float Asked = 0.1f;

    private static List<Vector3> Aim(Vector3 player, params Vector3[] waypoints) =>
        RouteLegs.AimPastStop([.. waypoints], player, Asked);

    [Fact]
    public void The_last_point_moves_on_by_what_the_walk_stops_short()
    {
        var aimed = Aim(Vector3.Zero, new(1, 5, 0), new(3, 5, 0));

        Assert.Equal(new Vector3(1, 5, 0), aimed[0]);
        Assert.Equal(2, aimed.Count);
        Assert.Equal(3.15f, aimed[1].X, 3);
        Assert.Equal(5f, aimed[1].Y);
        Assert.Equal(0f, aimed[1].Z, 3);
    }

    [Fact]
    public void A_single_point_is_approached_from_the_player()
    {
        var aimed = Assert.Single(Aim(new Vector3(2, 0, 3), new Vector3(2, 1, 1)));

        Assert.Equal(2f, aimed.X, 3);
        Assert.Equal(1f, aimed.Y);
        Assert.Equal(0.85f, aimed.Z, 3);
    }

    [Fact]
    public void Points_too_close_to_the_stop_give_no_direction()
    {
        // Within the stopping distance of the last point, the one before is not walked to: the way comes from further back.
        var aimed = Aim(Vector3.Zero, new(1, 0, 0), new(3, 0, 0.1f), new(3, 0, 0));

        Assert.True(aimed[^1].X > 3.14f);
        Assert.InRange(aimed[^1].Z, -0.001f, 0.001f);
    }

    [Theory]
    [InlineData(0.09f, false)] // as close as asked: no step
    [InlineData(0.20f, true)] // stayed there without the aim
    public void A_player_close_by_steps_onto_the_point_only_when_further_than_asked(float away, bool walks)
    {
        var aimed = Assert.Single(Aim(new Vector3(-away, 0, 0), Vector3.Zero));

        Assert.Equal(walks, aimed.X + away > RouteLegs.FixedTolerance);
    }

    [Fact]
    public void A_player_right_on_the_point_stays_there()
    {
        Assert.Equal(new Vector3(4, 0, 4), Assert.Single(Aim(new Vector3(4, 0.2f, 4), new Vector3(4, 0, 4))));
    }

    [Fact]
    public void The_points_given_are_left_as_they_are()
    {
        List<Vector3> waypoints = [new(1, 0, 0), new(3, 0, 0)];

        RouteLegs.AimPastStop(waypoints, Vector3.Zero, Asked);

        Assert.Equal(new Vector3(3, 0, 0), waypoints[1]);
    }
}
