using System.Collections.Generic;
using System.Numerics;
using TouristAuto.Domain;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>Walking off the end of a chain onto a lantern (vista 124, 27/12/2026): running flew 10.8y out and missed it.</summary>
public class WalkedStepTests
{
    private static List<RoutePoint> Route() =>
    [
        new(new Vector3(0, 9, 0), false),
        new(new Vector3(5, 9, 0), false, Walk: true),
        new(new Vector3(7, 0, 0), false),
    ];

    [Fact]
    public void The_walk_goes_from_its_point_to_the_next_one()
    {
        var route = Route();
        Assert.False(RouteLegs.IsWalked(route, 0));
        Assert.False(RouteLegs.IsWalked(route, 1)); // on the way to the edge
        Assert.True(RouteLegs.IsWalked(route, 2)); // from the edge down
        Assert.False(RouteLegs.IsWalked(route, 3)); // at the end
    }

    [Fact]
    public void It_is_kept_in_both_files_and_makes_another_route()
    {
        var route = new Route("vista-124", 397, Route());
        var json = RouteFile.Serialize(route);
        Assert.Contains("{ \"at\": [5.00, 9.00, 0.00], \"walk\": true }", json);
        Assert.Equal(route.Points, RouteFile.Parse(json).Points);

        var shipped = VistaOverrides.Parse("""{ "vistas": { "124": { "jumpPuzzle": { "route": [ { "at": [5, 9, 0], "walk": true }, { "at": [7, 0, 0] } ] } } } }""");
        Assert.True(shipped[124].JumpPuzzle!.Route![0].Walk);

        var running = Route();
        Assert.True(RouteEdit.SetWalk(running, 1, false));
        Assert.NotEqual(RouteFile.Fingerprint(route.Points), RouteFile.Fingerprint(running));
    }

    [Fact]
    public void A_recording_notes_where_the_player_walked()
    {
        var recorder = new RouteRecorder();
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(1, 0, 0), jumping: false);
        recorder.Sample(new Vector3(2, 0, 0), jumping: false, walking: true);
        recorder.Sample(new Vector3(3, 0, 0), jumping: false);

        Assert.Equal([false, true, false, false], System.Linq.Enumerable.Select(recorder.Points, p => p.Walk));
    }
}
