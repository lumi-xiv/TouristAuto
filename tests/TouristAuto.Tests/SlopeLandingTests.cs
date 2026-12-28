using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>
/// Vista 195 (22/12/2026): from the roof of vista 168, a jump down onto a sloping roof, a walk down that roof, then a
/// sprinting jump off its edge. The replay ran off the upper edge without jumping (03:51:11, the takeoff recorded past
/// the edge), then landed lower down the slope and 6 to 9 points further than recorded, taken for a fall (03:54:20).
/// </summary>
public class SlopeLandingTests
{
    // Along +X: the upper roof (107.6), a running jump down to 100, a walk down the slope to 96.3, the edge jump.
    private static readonly RoutePoint[] Route =
    [
        new(new Vector3(0, 107.6f, 0), false),
        new(new Vector3(1, 107.6f, 0), true),
        new(new Vector3(3, 100f, 0), false),
        new(new Vector3(3.3f, 99.6f, 0), false),
        new(new Vector3(3.6f, 99.2f, 0), false),
        new(new Vector3(3.9f, 98.8f, 0), false),
        new(new Vector3(4.2f, 98.4f, 0), false),
        new(new Vector3(4.5f, 98.0f, 0), false),
        new(new Vector3(4.8f, 97.6f, 0), false),
        new(new Vector3(5.1f, 97.2f, 0), false),
        new(new Vector3(5.4f, 96.8f, 0), false),
        new(new Vector3(6, 96.3f, 0), true, Sprint: true),
        new(new Vector3(40, 5f, 0), false),
    ];

    private static RoutePlayer JumpedDown()
    {
        var player = new RoutePlayer(Route, reach: 0.35f);
        player.Update(new Vector3(0, 107.6f, 0), jumping: false);
        player.Update(new Vector3(0.5f, 107.6f, 0), jumping: false);
        Assert.Equal(RouteAction.Jump, player.Update(new Vector3(1.0f, 107.6f, 0), jumping: false));
        player.Update(new Vector3(2f, 106f, 0.3f), jumping: true);
        player.Update(new Vector3(4f, 100f, 0.7f), jumping: true);
        return player;
    }

    [Fact]
    public void Landing_lower_down_the_slope_the_route_walks_is_not_a_fall()
    {
        var player = JumpedDown();

        // 2.4y under the recorded landing, still above the lowest point walked before the next jump (96.3).
        Assert.NotEqual(RouteAction.Fell, player.Update(new Vector3(4.6f, 97.6f, 0.8f), jumping: false));
    }

    [Fact]
    public void Landing_below_the_lowest_point_walked_before_the_next_jump_is_a_fall()
    {
        var player = JumpedDown();

        Assert.Equal(RouteAction.Fell, player.Update(new Vector3(4.6f, 94f, 0.8f), jumping: false));
    }

    [Fact]
    public void Landed_past_many_walking_points_the_next_takeoff_still_starts_the_jump()
    {
        var player = JumpedDown();
        player.Update(new Vector3(4.6f, 97.6f, 0.8f), jumping: false); // past the points of x 3 to 4.5

        RouteAction last = RouteAction.None;
        foreach (var x in new[] { 5.0f, 5.3f, 5.6f, 5.8f, 5.95f, 6.05f })
        {
            last = player.Update(new Vector3(x, 96.4f, 0f), jumping: false);
            if (last != RouteAction.None)
            {
                break;
            }
        }

        Assert.Equal(RouteAction.Jump, last);
        Assert.Equal(12, player.Reached);
    }
}

/// <summary>
/// The game shows a jump a frame after the key is pressed: by then a running player has moved on (about 0.1y at a jog,
/// 0.15y at a sprint). Taken where the game shows it, the takeoff of a jump made at the very edge is recorded in the
/// air past it, and the replay, waiting for that point, walks off the edge (vista 195, 22/12/2026 03:51:11).
/// </summary>
public class EdgeTakeoffRecordingTests
{
    [Fact]
    public void A_running_takeoff_is_recorded_where_the_player_last_stood_on_the_ground()
    {
        var recorder = new RouteRecorder();
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(0.4f, 0, 0), jumping: false);
        recorder.Sample(new Vector3(0.5f, 0, 0), jumping: false); // the last frame on the ground
        recorder.Sample(new Vector3(0.6f, 0, 0), jumping: true);  // the frame the game shows the jump

        var takeoff = recorder.Points[^1];
        Assert.True(takeoff.Jump);
        Assert.Equal(new Vector3(0.5f, 0, 0), takeoff.At);
    }

    [Fact]
    public void A_takeoff_on_the_last_walking_point_takes_its_place()
    {
        // Vista 195, 22/12/2026 04:05: points 21 and 22 at the same place, a walking point then the takeoff.
        var recorder = new RouteRecorder();
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(0.4f, 0, 0), jumping: false); // recorded: 0.4y from the start
        recorder.Sample(new Vector3(0.52f, 0, 0), jumping: true);

        Assert.Equal([new RoutePoint(Vector3.Zero, false), new RoutePoint(new Vector3(0.4f, 0, 0), true)], recorder.Points);
    }

    [Fact]
    public void A_sprinting_frame_a_little_longer_than_usual_still_takes_the_last_ground_position()
    {
        // Vista 195, 22/12/2026 04:05:59: a sprinting jump taken 0.18y back; a slower frame rate makes the frame longer.
        var recorder = new RouteRecorder();
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(0.4f, 0, 0), jumping: false);
        recorder.Sample(new Vector3(0.62f, 0, 0), jumping: true, sprinting: true);

        Assert.Equal(new Vector3(0.4f, 0, 0), recorder.Points[^1].At);
    }

    [Fact]
    public void A_last_ground_position_further_than_a_frame_away_is_not_used()
    {
        var recorder = new RouteRecorder();
        recorder.Start(Vector3.Zero);
        recorder.Sample(new Vector3(1, 0, 0), jumping: false);
        recorder.Sample(new Vector3(1.5f, 0, 0), jumping: true); // a hitch: 0.5y in one frame

        Assert.Equal(new Vector3(1.5f, 0, 0), recorder.Points[^1].At);
    }
}
