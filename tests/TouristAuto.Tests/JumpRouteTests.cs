using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using TouristAuto.Domain;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class RouteRecorderTests
{
    [Fact]
    public void Walking_is_recorded_every_min_step()
    {
        var recorder = new RouteRecorder(minStep: 0.3f);
        recorder.Start(Vector3.Zero);
        for (var i = 1; i <= 8; i++)
        {
            recorder.Sample(new Vector3(i * 0.16f, 0, 0), jumping: false);
        }

        // 0, then every second sample (0.32, 0.64, 0.96, 1.28): steps of 0.16 never land on the threshold.
        Assert.Equal(5, recorder.Points.Count);
        Assert.All(recorder.Points, p => Assert.False(p.Jump));
    }

    [Fact]
    public void Jump_records_takeoff_and_landing_but_not_the_arc()
    {
        var recorder = new RouteRecorder(minStep: 0.3f);
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(1, 0, 0), jumping: false);
        recorder.Sample(new Vector3(1.2f, 0, 0), jumping: true);
        recorder.Sample(new Vector3(2, 1.5f, 0), jumping: true);
        recorder.Sample(new Vector3(3, 2, 0), jumping: false);

        // The takeoff is the last position on the ground (1, 0, 0), in place of the walking point recorded there.
        Assert.Equal(
            [new RoutePoint(Vector3.Zero, false), new RoutePoint(new Vector3(1, 0, 0), true),
             new RoutePoint(new Vector3(3, 2, 0), false)],
            recorder.Points);
        Assert.Equal(1, recorder.Jumps);
    }

    [Fact]
    public void Sprint_at_takeoff_is_kept_on_the_takeoff_point()
    {
        var recorder = new RouteRecorder();
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(1, 0, 0), jumping: false);
        recorder.Sample(new Vector3(1.2f, 0, 0), jumping: true, sprinting: true);
        recorder.Sample(new Vector3(3, 2, 0), jumping: false, sprinting: true);

        Assert.Equal([false, true, false], recorder.Points.Select(p => p.Sprint));
    }

    [Fact]
    public void A_failed_attempt_is_erased_when_coming_back()
    {
        var recorder = new RouteRecorder();
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(1, 0, 0), jumping: false);
        recorder.Sample(new Vector3(2, 0, 0), jumping: false);
        recorder.Sample(new Vector3(2.2f, 0, 0), jumping: true);   // takeoff
        recorder.Sample(new Vector3(3, -1, 0), jumping: true);
        recorder.Sample(new Vector3(3.5f, -3, 0), jumping: false); // missed: landed 3y lower
        recorder.Sample(new Vector3(2.5f, -3, 0), jumping: false);
        recorder.Sample(new Vector3(1.5f, -1.5f, 0), jumping: false); // climbing back up
        recorder.Sample(new Vector3(1.1f, 0, 0), jumping: false);  // back near point 1: the attempt is erased

        Assert.Equal(1, recorder.Rewinds);
        Assert.Equal([Vector3.Zero, new Vector3(1, 0, 0)], recorder.Points.Select(p => p.At));
        Assert.Equal(0, recorder.Jumps);

        recorder.Sample(new Vector3(2, 0, 0), jumping: false);
        recorder.Sample(new Vector3(2.2f, 0, 0), jumping: true);
        recorder.Sample(new Vector3(4, 2, 0), jumping: false);     // made it

        Assert.Equal(
            [new RoutePoint(Vector3.Zero, false), new RoutePoint(new Vector3(1, 0, 0), false),
             new RoutePoint(new Vector3(2, 0, 0), true), new RoutePoint(new Vector3(4, 2, 0), false)],
            recorder.Points);
        Assert.Equal(1, recorder.Jumps);
    }

    [Fact]
    public void A_rewound_takeoff_becomes_a_walking_point()
    {
        var recorder = new RouteRecorder();
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(1, 0, 0), jumping: false);
        recorder.Sample(new Vector3(2, 0, 0), jumping: true, sprinting: true); // takeoff
        recorder.Sample(new Vector3(3, -3, 0), jumping: false);                // missed
        recorder.Sample(new Vector3(2.5f, -3, 0), jumping: false);
        recorder.Sample(new Vector3(2.1f, 0, 0), jumping: false);              // climbed back to the takeoff spot

        Assert.Equal(
            [new RoutePoint(Vector3.Zero, false), new RoutePoint(new Vector3(1, 0, 0), false), new RoutePoint(new Vector3(2, 0, 0), false)],
            recorder.Points);
        Assert.Equal(0, recorder.Jumps);
    }

    [Fact]
    public void Walking_back_over_the_last_points_is_not_a_rewind()
    {
        var recorder = new RouteRecorder();
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(0.4f, 0, 0), jumping: false);
        recorder.Sample(new Vector3(0.8f, 0, 0), jumping: false);
        recorder.Sample(new Vector3(0.6f, 0, 0), jumping: false); // a small step back: the last two points are kept

        Assert.Equal(0, recorder.Rewinds);
        Assert.Equal(3, recorder.Points.Count);
    }
}

public class RoutePlayerTests
{
    // Floor, takeoff, landing on a box (Y 2), takeoff on the box, landing on a shelf (Y 4).
    private static readonly RoutePoint[] Route =
    [
        new(new Vector3(0, 0, 0), false),
        new(new Vector3(1, 0, 0), true),
        new(new Vector3(3, 2, 0), false),
        new(new Vector3(4, 2, 0), true),
        new(new Vector3(6, 4, 0), false),
    ];

    [Fact]
    public void A_takeoff_point_waits_for_the_landing()
    {
        // Vista 9: the second takeoff is 0.03y from the first landing, reached while still in the air.
        RoutePoint[] route =
        [
            new(new Vector3(0, 0, 0), false),
            new(new Vector3(1, 0, 0), true),
            new(new Vector3(2, 1, 0), false),
            new(new Vector3(2.03f, 1, 0), true),
            new(new Vector3(3, 2, 0), false),
        ];
        var player = new RoutePlayer(route);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(0, 0, 0), jumping: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(1, 0, 0), jumping: false));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(2, 1, 0), jumping: true));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(2.03f, 1, 0), jumping: true));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(2.03f, 1, 0), jumping: false));
    }

    [Fact]
    public void The_jump_waits_until_the_takeoff_point_is_crossed_or_about_to_be()
    {
        // A hard jump from the edge of a roof (vista 195): jumping 0.3y early is a fall. One frame early is not: the jump
        // starts a frame or two after it is asked (about 20ms), and the edge may be a single frame past the takeoff.
        RoutePoint[] route = [new(new Vector3(0, 0, 0), false), new(new Vector3(2, 0, 0), true), new(new Vector3(4, 0, 0), false)];
        var player = new RoutePlayer(route);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(0, 0, 0), jumping: false));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(1.6f, 0, 0), jumping: false));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(1.7f, 0, 0), jumping: false));  // 0.3y early, next frame 0.2y early
        Assert.Equal(RouteAction.None, player.Update(new Vector3(1.8f, 0, 0), jumping: false));  // next frame 0.1y early
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(1.92f, 0, 0), jumping: false)); // next frame past it
    }

    [Fact]
    public void A_player_blocked_against_the_wall_of_the_jump_jumps_without_crossing()
    {
        // Vista 35, 20/12/2026 16:35: the first jump climbs onto a ledge; the takeoff point was recorded against
        // the wall, and the replay stopped 5cm short of it, pushed against the wall, for 6s.
        RoutePoint[] route =
        [
            new(new Vector3(97.17f, 55.49f, -471.66f), false),
            new(new Vector3(97.19f, 55.49f, -471.67f), true),
            new(new Vector3(97.79f, 57.22f, -471.85f), false),
        ];
        var player = new RoutePlayer(route, reach: 0.35f);
        var stuck = new Vector3(97.14194f, 55.494576f, -471.6395f);

        Assert.Equal(RouteAction.None, player.Update(stuck, jumping: false));
        Assert.Equal(RouteAction.None, player.Update(stuck, jumping: false, blocked: false));
        Assert.Equal(RouteAction.Jump, player.Update(stuck, jumping: false, blocked: true));
    }

    [Fact]
    public void A_blocked_player_out_of_reach_does_not_jump()
    {
        RoutePoint[] route = [new(new Vector3(0, 0, 0), false), new(new Vector3(2, 0, 0), true), new(new Vector3(4, 2, 0), false)];
        var player = new RoutePlayer(route);

        player.Update(new Vector3(0, 0, 0), jumping: false);
        Assert.Equal(RouteAction.None, player.Update(new Vector3(1.2f, 0, 0), jumping: false, blocked: true));
    }

    [Fact]
    public void A_straight_up_jump_triggers_on_reaching_the_point()
    {
        RoutePoint[] route = [new(new Vector3(0, 0, 0), false), new(new Vector3(1, 0, 0), true), new(new Vector3(1, 2, 0), false)];
        var player = new RoutePlayer(route);

        player.Update(new Vector3(0, 0, 0), jumping: false);
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(0.8f, 0, 0), jumping: false));
    }

    [Fact]
    public void Next_takeoff_tells_the_pace_of_the_coming_jump()
    {
        RoutePoint[] route =
        [
            new(new Vector3(0, 0, 0), false),
            new(new Vector3(1, 0, 0), true, Sprint: true),
            new(new Vector3(3, 2, 0), false),
            new(new Vector3(4, 2, 0), true),
            new(new Vector3(6, 4, 0), false),
        ];
        var player = new RoutePlayer(route);

        Assert.True(player.NextTakeoff?.Sprint);
        player.Update(new Vector3(0, 0, 0), jumping: false);
        player.Update(new Vector3(1, 0, 0), jumping: false);
        Assert.False(player.NextTakeoff?.Sprint);
        Assert.Equal(new Vector3(4, 2, 0), player.NextTakeoff?.At);
    }

    [Fact]
    public void Jumps_at_each_takeoff_point_then_is_done()
    {
        var player = new RoutePlayer(Route);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(0.1f, 0, 0), jumping: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(1, 0, 0), jumping: false));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(2, 1.5f, 0), jumping: true));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(3, 2, 0), jumping: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(4, 2, 0), jumping: false));
        Assert.Equal(RouteAction.Done, player.Update(new Vector3(6, 4, 0), jumping: false));
    }

    [Fact]
    public void Falling_below_the_reached_level_is_detected()
    {
        var player = new RoutePlayer(Route);
        player.Update(new Vector3(0, 0, 0), jumping: false);
        player.Update(new Vector3(1, 0, 0), jumping: false);
        player.Update(new Vector3(3, 2, 0), jumping: false);

        Assert.Equal(RouteAction.Fell, player.Update(new Vector3(3.5f, 0.5f, 0), jumping: false));
    }

    [Fact]
    public void A_point_above_is_not_reached_from_below()
    {
        var player = new RoutePlayer(Route);
        player.Update(new Vector3(0, 0, 0), jumping: false);
        player.Update(new Vector3(1, 0, 0), jumping: false);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(3, 0.2f, 0), jumping: false));
        Assert.Equal(2, player.Reached);
    }

    [Fact]
    public void A_downward_jump_landing_off_the_point_is_not_a_fall()
    {
        // Vista 205 (Lumi, 20/12/2026): takeoff at Y 18.7, landing 6.4y further at Y 14.7.
        RoutePoint[] route =
        [
            new(new Vector3(0, 4, 0), false),
            new(new Vector3(0.4f, 4, 0), true),
            new(new Vector3(6.4f, 0, 0), false),
        ];
        var player = new RoutePlayer(route);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(0, 4, 0), jumping: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(0.4f, 4, 0), jumping: false));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(0.45f, 4, 0), jumping: false)); // jump not started yet
        Assert.Equal(RouteAction.None, player.Update(new Vector3(3, 2, 0), jumping: true));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(7.2f, 0, 0), jumping: false)); // landed 0.8y off
        Assert.Equal(RouteAction.Done, player.Update(new Vector3(6.4f, 0, 0), jumping: false));
    }

    [Fact]
    public void Walking_down_to_the_next_point_is_not_a_fall()
    {
        // Vista 168, 22/12/2026 00:01:05: up a roof to its ridge (point 61, Y 68.48), then down to point 62 (Y 67.19):
        // 67.60 on the way down was taken for a fall below the ridge.
        RoutePoint[] route = [new(new Vector3(0, 0, 0), false), new(new Vector3(2, 2.54f, 0), false),
                              new(new Vector3(4, 1.25f, 0), false), new(new Vector3(4.5f, 1.25f, 0), false)];
        var player = new RoutePlayer(route, reach: 0.35f);
        player.Update(route[0].At, jumping: false);
        player.Update(route[1].At, jumping: false);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(3, 1.6f, 0), jumping: false));
        Assert.Equal(RouteAction.Fell, player.Update(new Vector3(3, 0.2f, 0), jumping: false));
    }

    [Fact]
    public void A_takeoff_recorded_above_the_slope_walked_still_starts_the_jump()
    {
        // Vista 168, 22/12/2026 00:09: down a steep roof, the player passed the takeoff of point 63 0.03y from it on
        // the ground plane but 0.33y below it, and lower still once past it: never within 0.35y in all, no jump.
        RoutePoint[] route = [new(new Vector3(0, 1, 0), false), new(new Vector3(0.48f, 1, 0), true),
                              new(new Vector3(3.35f, 2.22f, 0), false)];
        var player = new RoutePlayer(route, reach: 0.35f);
        player.Update(new Vector3(0, 0.8f, 0), jumping: false);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(0.25f, 0.8f, 0), jumping: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(0.55f, 0.6f, 0), jumping: false));
    }

    [Fact]
    public void Dropping_off_a_ledge_to_the_next_point_after_a_jump_is_not_a_fall()
    {
        // Vista 168, 22/12/2026 00:38: standing jump up to point 92 (Y 90.89), then the route walks off its ledge down to
        // point 93 (Y 89.16); back on the ground 0.74y short of 93, at its level, taken for a fall below 92.
        RoutePoint[] route = [new(new Vector3(0, 0, 0), true, Standing: true), new(new Vector3(1.37f, 1.24f, 0), false),
                              new(new Vector3(3.6f, -0.49f, 0), false), new(new Vector3(15, -0.49f, 0), false)];
        var player = new RoutePlayer(route, reach: 0.35f);

        Assert.Equal(RouteAction.Jump, player.Update(route[0].At, jumping: false, blocked: true));
        player.Update(new Vector3(0.7f, 1.0f, 0), jumping: true);
        player.Update(route[1].At, jumping: true);
        player.Update(new Vector3(1.4f, 1.24f, 0), jumping: false); // landed on 92
        player.Update(new Vector3(2.5f, 0.5f, 0), jumping: true);   // off the ledge

        Assert.Equal(RouteAction.None, player.Update(new Vector3(2.86f, -0.49f, 0), jumping: false));
        Assert.Equal(RouteAction.Fell, player.Update(new Vector3(2.86f, -2f, 0), jumping: false));
    }

    [Fact]
    public void A_running_jump_starts_one_step_before_the_takeoff_when_the_next_step_crosses_it()
    {
        // Vista 168, 22/12/2026 01:37:53: the edge is 0.1y past the takeoff of point 82, about one frame at a run. Jumped
        // 0.105y past it at 01:35:51; at 01:37:53, still short of it one frame and off the edge (0.12y past) the next.
        RoutePoint[] route = [new(new Vector3(0, 0, 0), false), new(new Vector3(1, 0, 0), true),
                              new(new Vector3(4, 1.8f, 0), false)];
        var player = new RoutePlayer(route, reach: 0.35f);
        player.Update(route[0].At, jumping: false);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(0.78f, 0, 0), jumping: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(0.90f, 0, 0), jumping: false));
    }

    [Fact]
    public void A_running_jump_starts_when_a_slightly_longer_next_step_would_cross_the_takeoff()
    {
        // Vista 195, 22/12/2026 04:16:14: the takeoff recorded on the last frame on the ground, the edge less than a
        // frame past it. Steps of 0.12y, the last on the ground 0.14y short of it, the next (0.13y) off the edge.
        RoutePoint[] route = [new(new Vector3(0, 0, 0), false), new(new Vector3(1, 0, 0), true),
                              new(new Vector3(4, -7f, 0), false)];
        var player = new RoutePlayer(route, reach: 0.35f);
        player.Update(new Vector3(0.50f, 0, 0), jumping: false);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(0.62f, 0, 0), jumping: false));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(0.74f, 0, 0), jumping: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(0.86f, 0, 0), jumping: false));
    }

    [Fact]
    public void Standing_short_of_a_running_takeoff_does_not_start_the_jump()
    {
        RoutePoint[] route = [new(new Vector3(0, 0, 0), false), new(new Vector3(1, 0, 0), true),
                              new(new Vector3(4, 1.8f, 0), false)];
        var player = new RoutePlayer(route, reach: 0.35f);
        player.Update(route[0].At, jumping: false);
        player.Update(new Vector3(0.90f, 0, 0), jumping: false);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(0.90f, 0, 0), jumping: false));
    }

    [Fact]
    public void A_takeoff_on_another_level_does_not_start_the_jump()
    {
        RoutePoint[] route = [new(new Vector3(0, 1, 0), false), new(new Vector3(0.48f, 1, 0), true),
                              new(new Vector3(3.35f, 2.22f, 0), false)];
        var player = new RoutePlayer(route, reach: 0.35f, fallMargin: 5f);
        player.Update(new Vector3(0, 1, 0), jumping: false);

        // Straight under the takeoff, a floor lower (a jump of the tower climbs 1.7y).
        Assert.Equal(RouteAction.None, player.Update(new Vector3(0.55f, -0.7f, 0), jumping: false));
    }

    [Fact]
    public void A_missed_upward_jump_is_a_fall()
    {
        var player = new RoutePlayer(Route);
        player.Update(new Vector3(0, 0, 0), jumping: false);
        player.Update(new Vector3(1, 0, 0), jumping: false);
        player.Update(new Vector3(2, 1, 0), jumping: true);

        // Landed back on the floor (Y 0) instead of the box (Y 2).
        Assert.Equal(RouteAction.Fell, player.Update(new Vector3(2.5f, 0, 0), jumping: false));
    }

    [Fact]
    public void A_missed_walking_point_is_skipped()
    {
        RoutePoint[] walk = [new(new Vector3(0, 0, 0), false), new(new Vector3(1, 0, 0), false), new(new Vector3(2, 0, 0), false)];
        var player = new RoutePlayer(walk);
        player.Update(new Vector3(0, 0, 0), jumping: false);

        Assert.Equal(RouteAction.Done, player.Update(new Vector3(2, 0, 0), jumping: false));
    }
}

public class JumpRouteDataTests
{
    [Fact]
    public void Route_is_read_from_the_data_file()
    {
        const string json = """
            { "vistas": { "9": { "jumpPuzzle": { "route": [ { "at": [1, 2, 3] }, { "at": [4, 5, 6], "jump": true } ] } } } }
            """;

        var puzzle = VistaOverrides.Parse(json)[9].JumpPuzzle!;

        Assert.Equal([new RoutePoint(new Vector3(1, 2, 3), false), new RoutePoint(new Vector3(4, 5, 6), true)], puzzle.Route!);
        Assert.Equal(new Vector3(1, 2, 3), puzzle.EffectiveStart);
    }

    [Fact]
    public void Sprint_and_after_are_read_from_the_data_file()
    {
        const string json = """
            { "vistas": { "195": { "jumpPuzzle": { "after": 168, "route": [ { "at": [1, 2, 3] }, { "at": [4, 5, 6], "jump": true, "sprint": true } ] } } } }
            """;

        var puzzle = VistaOverrides.Parse(json)[195].JumpPuzzle!;

        Assert.Equal(168, puzzle.After);
        Assert.True(puzzle.Route![1].Sprint);
        Assert.False(puzzle.Route[0].Sprint);
    }

    [Fact]
    public void Empty_route_is_rejected() =>
        Assert.Throws<JsonException>(() => VistaOverrides.Parse("""{ "vistas": { "9": { "jumpPuzzle": { "route": [] } } } }"""));
}

public class RouteChainTests
{
    private static JumpPuzzle Puzzle(int? after, params float[] xs) =>
        new(null, null, xs.Select(x => new RoutePoint(new Vector3(x, 0, 0), false)).ToList()) { After = after };

    [Fact]
    public void Lead_is_the_route_of_the_vistas_done_before()
    {
        var puzzles = new Dictionary<int, JumpPuzzle> { [168] = Puzzle(null, 1, 2), [195] = Puzzle(168, 3, 4), [999] = Puzzle(195, 5) };

        var parts = RouteChain.LeadParts(195, puzzles, out var problem)!;
        Assert.Equal(["vista-168"], parts.Select(p => p.Name));
        Assert.Equal([1f, 2f], parts.SelectMany(p => p.Points).Select(p => p.At.X));
        Assert.Null(problem);
        parts = RouteChain.LeadParts(999, puzzles, out _)!;
        Assert.Equal(["vista-168", "vista-195"], parts.Select(p => p.Name));
        Assert.Equal([1f, 2f, 3f, 4f], parts.SelectMany(p => p.Points).Select(p => p.At.X));
        Assert.Null(RouteChain.LeadParts(168, puzzles, out _));
    }

    [Fact]
    public void The_lead_of_a_puzzle_is_all_its_parts_in_a_row()
    {
        var puzzles = new Dictionary<int, JumpPuzzle> { [168] = Puzzle(null, 1, 2), [195] = Puzzle(168, 3, 4), [999] = Puzzle(195, 5) };
        var puzzle = puzzles[999] with { LeadParts = RouteChain.LeadParts(999, puzzles, out _) };

        Assert.Equal([1f, 2f, 3f, 4f], puzzle.Lead!.Select(p => p.At.X));
        Assert.Null(puzzles[168].Lead);
    }

    [Fact]
    public void A_missing_route_before_is_a_problem()
    {
        var puzzles = new Dictionary<int, JumpPuzzle> { [168] = new(null, null), [195] = Puzzle(168, 3) };

        Assert.Null(RouteChain.LeadParts(195, puzzles, out var problem));
        Assert.Equal("#195 comes after #168, which has no recorded route", problem);
    }

    [Fact]
    public void A_loop_is_a_problem()
    {
        var puzzles = new Dictionary<int, JumpPuzzle> { [1] = Puzzle(2, 1), [2] = Puzzle(1, 2) };

        Assert.Null(RouteChain.LeadParts(1, puzzles, out var problem));
        Assert.Equal("#1: the \"after\" chain loops", problem);
    }
}

public class JumpRequestTests
{
    private static readonly DateTime T0 = new(2026, 12, 20, 5, 1, 7, DateTimeKind.Utc);

    [Fact]
    public void A_jump_the_game_swallowed_is_asked_again()
    {
        // Vista 35 (20/12/2026, 05:01:07): asked 88 ms after dismounting, "accepted", but no jump happened.
        var request = new JumpRequest();
        request.Ask(T0);

        Assert.Equal(JumpStatus.Waiting, request.Update(T0.AddMilliseconds(100), jumping: false));
        Assert.Equal(JumpStatus.Retry, request.Update(T0.AddMilliseconds(350), jumping: false));
        Assert.Equal(JumpStatus.Waiting, request.Update(T0.AddMilliseconds(400), jumping: false));
        Assert.Equal(JumpStatus.Retry, request.Update(T0.AddMilliseconds(700), jumping: false));
        Assert.Equal(JumpStatus.Started, request.Update(T0.AddMilliseconds(750), jumping: true));
        Assert.False(request.Pending);
    }

    [Fact]
    public void A_jump_that_never_starts_fails()
    {
        var request = new JumpRequest();
        request.Ask(T0);

        Assert.Equal(JumpStatus.Failed, request.Update(T0.AddMilliseconds(1600), jumping: false));
        Assert.False(request.Pending);
    }
}

public class RouteLegsTests
{
    private static RoutePoint P(float x, bool jump = false) => new(new Vector3(x, 0, 0), jump);

    [Fact]
    public void A_leg_ends_at_the_landing_of_its_jump()
    {
        // Vista 35: walk 0, takeoff 1, land 2, takeoff 3, land 4.
        RoutePoint[] route = [P(0), P(1, true), P(2), P(3, true), P(4), P(5)];

        Assert.Equal(2, RouteLegs.End(route, 0));
        Assert.Equal(4, RouteLegs.End(route, 2));
        Assert.Equal(5, RouteLegs.End(route, 4));
    }

    [Fact]
    public void A_route_without_jumps_is_one_leg()
    {
        RoutePoint[] route = [P(0), P(1), P(2)];

        Assert.Equal(2, RouteLegs.End(route, 0));
    }

    [Fact]
    public void A_leg_keeps_going_past_the_landing_of_its_jump()
    {
        // Vista 35, 20/12/2026 16:51: jump 3 fell short of the plank (to the floor, 3 times). A player holds the key
        // until touching down; vnavmesh let go as soon as the landing point was within its tolerance, in the air.
        RoutePoint[] route =
        [
            new(new Vector3(96.82f, 61.12f, -476.03f), false),
            new(new Vector3(96.78f, 61.34f, -476.22f), true),
            new(new Vector3(96.46f, 62.09f, -477.98f), false),
            new(new Vector3(96.52f, 62.09f, -477.66f), false),
        ];

        var waypoints = RouteLegs.Waypoints(route, 0, overrun: 0.5f);

        Assert.Equal(4, waypoints.Count);
        Assert.Equal(route[2].At, waypoints[2]);
        var beyond = waypoints[3] - route[2].At;
        Assert.Equal(0f, beyond.Y);
        Assert.Equal(0.5f, new Vector2(beyond.X, beyond.Z).Length(), 3);
        var jump = route[2].At - route[1].At;
        Assert.True(Vector2.Dot(new Vector2(beyond.X, beyond.Z), new Vector2(jump.X, jump.Z)) > 0);
    }

    [Fact]
    public void The_last_leg_and_a_straight_up_jump_do_not_go_past_their_end()
    {
        RoutePoint[] walk = [P(0), P(1), P(2)];
        RoutePoint[] up = [new(new Vector3(0, 0, 0), true), new(new Vector3(0.1f, 2, 0), false), P(3)];

        Assert.Equal([walk[1].At, walk[2].At], RouteLegs.Waypoints(walk, 1));
        Assert.Equal([up[0].At, up[1].At], RouteLegs.Waypoints(up, 0));
    }

    [Fact]
    public void A_takeoff_on_the_last_point_ends_the_leg_there()
    {
        RoutePoint[] route = [P(0), P(1, true)];

        Assert.Equal(1, RouteLegs.End(route, 0));
    }
}

public class StandingJumpTests
{
    private static readonly DateTime T0 = new(2026, 12, 20, 17, 29, 27, DateTimeKind.Utc);

    [Fact]
    public void Running_is_never_still_and_one_still_frame_counts_for_a_while()
    {
        var stillness = new Stillness();
        for (var i = 0; i < 10; i++)
        {
            stillness.Update(T0.AddMilliseconds(16 * i), new Vector3(0.1f * i, 0, 0)); // running, 6 y/s
        }

        Assert.False(stillness.StillWithin(T0.AddMilliseconds(144), TimeSpan.FromMilliseconds(250)));

        stillness.Update(T0.AddMilliseconds(160), new Vector3(0.9f, 0.3f, 0)); // stopped (a step up is not a move)
        stillness.Update(T0.AddMilliseconds(176), new Vector3(1.0f, 0.5f, 0)); // forward + jump
        Assert.True(stillness.StillWithin(T0.AddMilliseconds(176), TimeSpan.FromMilliseconds(250)));
        Assert.False(stillness.StillWithin(T0.AddMilliseconds(500), TimeSpan.FromMilliseconds(250)));
    }

    [Fact]
    public void A_jump_from_standing_still_is_recorded_standing()
    {
        var recorder = new RouteRecorder();
        recorder.Start(new Vector3(0, 0, 0));
        recorder.Sample(new Vector3(1, 0, 0), jumping: false);
        recorder.Sample(new Vector3(1.05f, 0.1f, 0), jumping: true, standing: true);
        recorder.Sample(new Vector3(2, 0.7f, 0), jumping: false);

        Assert.Equal([false, false, true, false], recorder.Points.Select(p => p.Standing));
    }

    [Fact]
    public void Standing_is_read_from_the_data_file()
    {
        const string json = """
            { "vistas": { "35": { "jumpPuzzle": { "route": [ { "at": [1, 2, 3] }, { "at": [4, 5, 6], "jump": true, "standing": true } ] } } } }
            """;
        var puzzle = VistaOverrides.Parse(json)[35].JumpPuzzle!;

        Assert.True(puzzle.Route![1].Standing);
        Assert.False(puzzle.Route[0].Standing);
    }

    [Fact]
    public void A_standing_jump_waits_for_the_player_to_stop_at_the_takeoff()
    {
        // Vista 35, 17:34: jump 3 replayed running flew 5.9y past the ledge Lumi reached from standing still (1.65y).
        RoutePoint[] route =
        [
            new(new Vector3(97.00f, 60.45f, -475.49f), false),
            new(new Vector3(96.99f, 60.47f, -475.50f), true, Standing: true),
            new(new Vector3(96.41f, 60.69f, -477.04f), false),
        ];
        var player = new RoutePlayer(route, reach: 0.35f);
        player.Update(route[0].At, jumping: false);

        Assert.Equal(RouteAction.None, player.Update(new Vector3(96.95f, 60.5f, -475.6f), jumping: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(96.95f, 60.5f, -475.6f), jumping: false, blocked: true));
    }

    [Fact]
    public void A_leg_stops_at_a_standing_takeoff_and_the_jump_leg_goes_to_the_landing()
    {
        RoutePoint[] route =
        [
            new(new Vector3(0, 0, 0), false),
            new(new Vector3(1, 0, 0), true, Standing: true),
            new(new Vector3(3, 0, 0), false),
            new(new Vector3(4, 0, 0), false),
        ];

        Assert.Equal(1, RouteLegs.End(route, 0));
        Assert.Equal([route[0].At, route[1].At], RouteLegs.Waypoints(route, 0));
        Assert.Equal([route[2].At, new Vector3(3.5f, 0, 0)], RouteLegs.JumpWaypoints(route, 1));
        Assert.Equal(3, RouteLegs.End(route, 2));
    }
}

public class RouteInTheAirTests
{
    [Fact]
    public void Points_passed_in_the_air_do_not_raise_the_floor()
    {
        // Vista 35, 17:41:58 and 17:42:20: jump 6 passed points 22-23 in the air and landed 0.6y below the recorded
        // landing, where the 2 good runs landed too: it was taken for a fall from the level of point 23.
        RoutePoint[] route =
        [
            new(new Vector3(94.69f, 63.45f, -483.63f), true),
            new(new Vector3(92.83f, 65.13f, -485.28f), false),
            new(new Vector3(92.69f, 65.29f, -485.52f), false),
            new(new Vector3(92.55f, 65.46f, -485.78f), false),
            new(new Vector3(92.40f, 65.48f, -486.25f), true),
            new(new Vector3(93.87f, 66.89f, -486.38f), false),
        ];
        var player = new RoutePlayer(route, reach: 0.35f);

        Assert.Equal(RouteAction.Jump, player.Update(route[0].At, jumping: false));
        player.Update(new Vector3(93.5f, 64.8f, -484.6f), jumping: true);
        player.Update(route[2].At, jumping: true);
        player.Update(route[3].At, jumping: true);
        player.Update(route[3].At, jumping: true);
        Assert.Equal(4, player.Reached); // "fell during the jump puzzle after point 24/32"
        Assert.Equal(RouteAction.None, player.Update(new Vector3(91.552704f, 64.52788f, -486.22598f), jumping: false));
    }

    [Fact]
    public void The_route_is_done_only_once_landed()
    {
        // Vista 35, 17:41:02: the last two points were passed in the air, the emote was played 2.3y from the vista.
        RoutePoint[] route =
        [
            new(new Vector3(94.81f, 68.31f, -486.32f), true),
            new(new Vector3(96.30f, 69.86f, -485.98f), false),
            new(new Vector3(96.49f, 70.11f, -485.98f), false),
        ];
        var player = new RoutePlayer(route, reach: 0.35f);

        Assert.Equal(RouteAction.Jump, player.Update(route[0].At, jumping: false));
        Assert.Equal(RouteAction.None, player.Update(route[1].At, jumping: true));
        Assert.Equal(RouteAction.None, player.Update(route[2].At, jumping: true));
        Assert.Equal(RouteAction.Done, player.Update(route[2].At, jumping: false));
    }

    [Fact]
    public void Landing_below_the_last_point_after_passing_it_in_the_air_is_a_fall()
    {
        // Vista 35, 21/12/2026 21:10:05: the last jump passed points 31-32 in the air and landed 2.3y past them, 2y
        // lower: "jump puzzle done", then the emote was played 2.4y below the vista point.
        RoutePoint[] route =
        [
            new(new Vector3(94.81f, 68.31f, -486.32f), true),
            new(new Vector3(96.30f, 69.86f, -485.98f), false),
            new(new Vector3(96.49f, 70.11f, -485.98f), false),
        ];
        var player = new RoutePlayer(route, reach: 0.35f);

        Assert.Equal(RouteAction.Jump, player.Update(route[0].At, jumping: false));
        Assert.Equal(RouteAction.None, player.Update(route[1].At, jumping: true));
        Assert.Equal(RouteAction.None, player.Update(route[2].At, jumping: true));
        Assert.Equal(RouteAction.Fell, player.Update(new Vector3(98.52072f, 67.82017f, -485.30966f), jumping: false));
    }
}

/// <summary>"Replay from here": a route replayed from one of its points, the player standing on it.</summary>
public class RouteStartTests
{
    private static RoutePoint P(float x, float y = 0) => new(new Vector3(x, y, 0), false);

    [Fact]
    public void A_replay_started_at_a_point_counts_the_points_before_as_reached()
    {
        var route = new[] { P(0), P(1), P(2), P(3) };
        var player = new RoutePlayer(route, start: 2);
        Assert.Equal(2, player.Reached);
        Assert.Equal(RouteAction.None, player.Update(new Vector3(2, 0, 0), jumping: false));
        Assert.Equal(3, player.Reached);
    }

    [Fact]
    public void A_replay_started_on_a_standing_takeoff_jumps_once_stopped()
    {
        var route = new[] { P(0), new RoutePoint(new Vector3(1, 0, 0), true, Standing: true), P(2, 1) };
        var player = new RoutePlayer(route, start: 1);
        Assert.Equal(RouteAction.None, player.Update(new Vector3(1, 0, 0), jumping: false, blocked: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(1, 0, 0), jumping: false, blocked: true));
    }

    [Fact]
    public void A_replay_started_beside_a_standing_takeoff_does_not_jump_while_walking_to_it()
    {
        // Vista 35, 23/12/2026 22:14:36: dismounted 0.6y from the first point, jumped 0.22y before it while still
        // walking to it, 90 degrees off the jump, and fell.
        RoutePoint[] route =
        [
            new(new Vector3(97.12f, 55.49f, -471.86f), true, Standing: true),
            new(new Vector3(97.77f, 57.22f, -472.07f), false),
        ];
        var player = new RoutePlayer(route, reach: 0.35f);
        Assert.Equal(RouteAction.None, player.Update(new Vector3(97.31f, 55.50f, -471.27f), jumping: false));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(97.19f, 55.49f, -471.65f), jumping: false));
        Assert.Equal(RouteAction.None, player.Update(new Vector3(97.13f, 55.49f, -471.83f), jumping: false));
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(97.13f, 55.49f, -471.83f), jumping: false, blocked: true));
    }

    [Fact]
    public void A_replay_started_high_up_measures_falls_from_the_start_point()
    {
        var route = new[] { P(0), P(1, 5), P(2, 5) };
        var player = new RoutePlayer(route, start: 1);
        Assert.Equal(RouteAction.Fell, player.Update(new Vector3(1, 3.5f, 0), jumping: false));
    }
}

public class RecordingWorthSavingTests
{
    [Fact]
    public void A_recording_back_to_its_start_point_has_no_route()
    {
        // Vista 9, 21/12/2026 21:20: one jump in place, erased as a failed try: 1 point left, saved, and it took the
        // place of the built-in route.
        var recorder = new RouteRecorder();
        var start = new Vector3(80.66f, 10f, -168.12f);
        recorder.Start(start);
        recorder.Sample(start, jumping: true);
        recorder.Sample(start, jumping: false); // landed (21:20:31.249)
        recorder.Sample(start, jumping: false); // failed try erased on the next frame (21:20:31.269)
        Assert.Single(recorder.Points);
        Assert.False(recorder.HasRoute);
    }

    [Fact]
    public void A_recording_that_moved_has_a_route()
    {
        var recorder = new RouteRecorder();
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(1, 0, 0), jumping: false);
        Assert.True(recorder.HasRoute);
    }
}

/// <summary>Facing the landing before a jump made from standing still (vista 9, 21/12/2026 21:23:09: turned ~80° away from
/// a 1.8y ledge, the jump went straight up and fell back).</summary>
public class JumpFacingTests
{
    [Fact]
    public void The_heading_of_a_jump_follows_the_game_rotation()
    {
        // The game's rotation: 0 faces +Z, a quarter turn (pi/2) faces +X.
        Assert.Equal(0f, JumpFacing.Heading(Vector3.Zero, new Vector3(0, 5, 2)), 3);
        Assert.Equal(MathF.PI / 2, JumpFacing.Heading(Vector3.Zero, new Vector3(3, 0, 0)), 3);
        Assert.Equal(-MathF.PI / 2, JumpFacing.Heading(Vector3.Zero, new Vector3(-3, 0, 0)), 3);
    }

    [Fact]
    public void The_angle_off_is_measured_the_short_way_round()
    {
        Assert.Equal(90f, JumpFacing.DegreesOff(0f, Vector3.Zero, new Vector3(1, 0, 0)), 1);
        // Facing just left of -Z, jumping just right of -Z: 2 degrees apart, not 358.
        var almostBack = MathF.PI - 0.01745f;
        var jump = new Vector3(MathF.Sin(-MathF.PI + 0.01745f), 0, MathF.Cos(-MathF.PI + 0.01745f));
        Assert.Equal(2f, JumpFacing.DegreesOff(almostBack, Vector3.Zero, jump), 1);
    }

    [Fact]
    public void The_vista_9_ledge_jump_was_taken_about_80_degrees_off()
    {
        // Facing the direction of jump 1 at the takeoff of jump 2 (recording of 21:22:33).
        var facing = JumpFacing.Heading(new Vector3(81.90f, 10f, -170.12f), new Vector3(82.58f, 10.9f, -169.58f));
        var off = JumpFacing.DegreesOff(facing, new Vector3(82.57f, 10.9f, -169.57f), new Vector3(82.03f, 12.7f, -168.63f));
        Assert.InRange(off, 75f, 90f);
    }
}
