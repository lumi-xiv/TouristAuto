using System.Collections.Generic;
using System.Numerics;
using TouristAuto.Domain;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>
/// A jump after a short run-up: stop on the takeoff point, face the landing, run <c>runUp</c> yalms from where the
/// player stopped, then jump. Vista 168, 21/12/2026: the 2.6y jump falls short from standing still and lands 2.9y too
/// far at full run; 0.12y of run-up landed it (23:04:54), 0.18y flew past the ledge (23:26:55, 23:28:52).
/// </summary>
public class ShortRunUpTests
{
    private static RoutePoint P(float x, float y = 0) => new(new Vector3(x, y, 0), false);

    private static RoutePoint RunUpAt(float x, float runUp) => new(new Vector3(x, 0, 0), true, RunUp: runUp);

    // 0 walk, 1 takeoff after a 0.06y run-up, 2 landing, 3 walk.
    private static RoutePoint[] Route() => [P(0), RunUpAt(1, 0.06f), P(3.5f, 0.2f), P(4, 0.2f)];

    [Fact]
    public void A_leg_stops_on_the_takeoff_of_a_short_run_up()
    {
        var route = Route();

        Assert.Equal(1, RouteLegs.End(route, 0));
        Assert.Equal([route[0].At, route[1].At], RouteLegs.Waypoints(route, 0));
        Assert.True(RouteLegs.IsRunUpTakeoff(route, 1));
        Assert.False(RouteLegs.IsRunUpTakeoff(route, 0));
    }

    [Fact]
    public void Landed_past_a_walking_point_on_a_run_up_takeoff_the_run_up_starts()
    {
        // Vista 168, 22/12/2026 01:19:06: the jump landed 0.39y past its landing point (out of reach), right on the
        // run-up takeoff after it; the leg skipped the landing point, the route player waited for it: stuck.
        RoutePoint[] route = [new(new Vector3(0, 0, 0), true), P(2), RunUpAt(2.35f, 0.01f), P(4, 1.7f)];
        var player = new RoutePlayer(route, reach: 0.35f);
        var landed = new Vector3(2.39f, 0, 0);

        Assert.Equal(RouteAction.Jump, player.Update(route[0].At, jumping: false));
        player.Update(new Vector3(1, 1, 0), jumping: true);
        Assert.Equal(RouteAction.None, player.Update(landed, jumping: false));

        Assert.Equal(RouteAction.RunUp, player.Update(landed, jumping: false, blocked: true));
        Assert.Equal(2, player.Reached);
    }

    [Fact]
    public void The_run_up_is_measured_from_where_the_player_stopped()
    {
        var route = Route();
        var player = new RoutePlayer(route, reach: 0.35f);
        // vnavmesh stops within 0.1y of the takeoff point: here 0.08y short of it.
        var stop = new Vector3(0.92f, 0, 0);

        Assert.Equal(RouteAction.None, player.Update(route[0].At, jumping: false));
        Assert.Equal(RouteAction.None, player.Update(stop, jumping: false));
        Assert.Equal(RouteAction.RunUp, player.Update(stop, jumping: false, blocked: true));
        Assert.Equal(stop, player.RunUpFrom);
        // Standing still on purpose is not being blocked short of the takeoff (vista 168, 23:24:26).
        Assert.Equal(RouteAction.None, player.Update(stop, jumping: false, blocked: true));
        // Past the takeoff point already, but only 0.05y of run-up: not yet.
        Assert.Equal(RouteAction.None, player.Update(new Vector3(0.97f, 0, 0), jumping: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(0.99f, 0, 0), jumping: false));
        Assert.Equal(2, player.Reached);
    }

    [Fact]
    public void A_replay_started_on_a_short_run_up_takeoff_stops_there_first()
    {
        var route = Route();
        var player = new RoutePlayer(route, reach: 0.35f, start: 1);

        Assert.Equal(RouteAction.None, player.Update(route[1].At, jumping: false));
        Assert.Equal(RouteAction.RunUp, player.Update(route[1].At, jumping: false, blocked: true));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(1.07f, 0, 0), jumping: false));
    }

    [Fact]
    public void A_short_run_up_goes_on_a_jump_only_and_excludes_standing_and_sprint()
    {
        List<RoutePoint> route = [P(0), new(new Vector3(1, 0, 0), true, Sprint: true), P(2)];

        Assert.False(RouteEdit.SetRunUp(route, 0, 0.06f)); // not a jump
        Assert.False(RouteEdit.SetRunUp(route, 1, -0.01f));
        Assert.False(RouteEdit.SetRunUp(route, 1, RouteEdit.MaxRunUp + 0.01f));

        Assert.True(RouteEdit.SetRunUp(route, 1, 0.06f));
        Assert.Equal(new RoutePoint(new Vector3(1, 0, 0), true, RunUp: 0.06f), route[1]);

        Assert.True(RouteEdit.SetStanding(route, 1, true));
        Assert.Equal(new RoutePoint(new Vector3(1, 0, 0), true, Standing: true), route[1]);

        Assert.True(RouteEdit.SetRunUp(route, 1, 0.06f));
        Assert.True(RouteEdit.SetSprint(route, 1, true));
        Assert.Equal(new RoutePoint(new Vector3(1, 0, 0), true, Sprint: true), route[1]);

        Assert.True(RouteEdit.SetRunUp(route, 1, 0.06f));
        Assert.True(RouteEdit.SetJump(route, 1, false));
        Assert.Equal(new RoutePoint(new Vector3(1, 0, 0), false), route[1]);
    }

    [Fact]
    public void A_short_run_up_is_saved_in_yalms_and_read_back()
    {
        var route = new Route("vista-168", 628, Route());

        var json = RouteFile.Serialize(route);

        Assert.Contains("{ \"at\": [1.00, 0.00, 0.00], \"jump\": true, \"runUp\": 0.06 }", json);
        Assert.Equal(route.Points, RouteFile.Parse(json).Points);
    }

    [Theory]
    [InlineData("{ \"at\": [0, 0, 0], \"runUp\": 0.06 }")]
    [InlineData("{ \"at\": [0, 0, 0], \"jump\": true, \"runUp\": -0.1 }")]
    [InlineData("{ \"at\": [0, 0, 0], \"jump\": true, \"runUp\": 9 }")]
    public void A_short_run_up_that_cannot_be_replayed_is_refused_by_point_number(string point)
    {
        var json = "{ \"name\": \"vista-168\", \"territory\": 628, \"route\": [ " + point + ", { \"at\": [1, 0, 0] } ] }";

        var error = Assert.Throws<RouteFileException>(() => RouteFile.Parse(json));
        Assert.Contains("point 1", error.Message);
    }

    [Fact]
    public void A_short_run_up_is_read_from_the_data_file()
    {
        const string json = """
            { "vistas": { "168": { "jumpPuzzle": { "route": [ { "at": [1, 2, 3] }, { "at": [4, 5, 6], "jump": true, "runUp": 0.06 }, { "at": [7, 8, 9] } ] } } } }
            """;
        var puzzle = VistaOverrides.Parse(json)[168].JumpPuzzle!;

        Assert.Equal(0.06f, puzzle.Route![1].RunUp);
        Assert.Equal(0f, puzzle.Route[0].RunUp);
    }

    [Fact]
    public void A_short_run_up_takeoff_has_its_own_colour()
    {
        Assert.Equal(PointKind.RunUpTakeoff, PointStyle.Of(Route(), 1));
    }
}
