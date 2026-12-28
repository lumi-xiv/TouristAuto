using System;
using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>
/// The recorder tells a short run-up from a standing jump and a running jump by how far the player moved between the
/// last frame standing still and the takeoff: almost nothing is a standing jump, a few centimetres a short run-up
/// (recorded on the spot where the player stood, with the run-up to set), more a running jump.
/// </summary>
public class RunUpRecordingTests
{
    private static RouteRecorder Started()
    {
        var recorder = new RouteRecorder();
        recorder.Start(new Vector3(-1, 0, 0));
        return recorder;
    }

    [Fact]
    public void A_jump_a_few_centimetres_after_standing_still_is_a_short_run_up_from_the_spot_stood_on()
    {
        var recorder = Started();
        var stood = new Vector3(0, 0, 0);

        recorder.Sample(new Vector3(0.07f, 0, 0), jumping: true, stillFrom: stood);

        var takeoff = recorder.Points[^1];
        Assert.True(takeoff.Jump);
        Assert.False(takeoff.Standing);
        Assert.Equal(stood, takeoff.At);
        Assert.Equal(0.02f, takeoff.RunUp, 3);
    }

    [Fact]
    public void A_jump_from_the_spot_stood_on_is_a_standing_jump()
    {
        var recorder = Started();

        recorder.Sample(new Vector3(0.005f, 0, 0), jumping: true, stillFrom: Vector3.Zero);

        var takeoff = recorder.Points[^1];
        Assert.True(takeoff.Standing);
        Assert.Equal(0f, takeoff.RunUp);
        Assert.Equal(new Vector3(0.005f, 0, 0), takeoff.At);
    }

    [Fact]
    public void A_jump_after_a_longer_run_from_standing_still_is_a_running_jump()
    {
        var recorder = Started();

        recorder.Sample(new Vector3(0.5f, 0, 0), jumping: true, stillFrom: Vector3.Zero);

        var takeoff = recorder.Points[^1];
        Assert.False(takeoff.Standing);
        Assert.Equal(0f, takeoff.RunUp);
        Assert.Equal(new Vector3(0.5f, 0, 0), takeoff.At);
    }

    [Theory]
    // Measured at takeoff at 50 fps, recordings and replays of vistas 165, 168, 195 and 263 up to 24/12/2026: the run-up
    // grows by steps, one per frame, and the set value must fall between two of them. Both ends of each step.
    [InlineData(0.025f, 0.01f)]
    [InlineData(0.045f, 0.01f)]
    [InlineData(0.06f, 0.02f)]
    [InlineData(0.08f, 0.02f)]
    [InlineData(0.11f, 0.05f)]
    [InlineData(0.14f, 0.05f)]
    [InlineData(0.16f, 0.10f)]
    [InlineData(0.19f, 0.10f)]
    [InlineData(0.24f, 0.15f)]
    [InlineData(0.28f, 0.15f)]
    [InlineData(0.31f, 0.22f)]
    [InlineData(0.37f, 0.22f)]
    public void The_run_up_set_is_between_two_frames_so_that_the_replay_jumps_on_the_same_one(float measured, float set)
    {
        Assert.Equal(set, RouteRecorder.RunUpToSet(measured), 3);
    }

    [Fact]
    public void A_run_up_of_a_third_of_a_yalm_is_still_a_short_run_up()
    {
        // Vista 263, point 44: only lands with 0.31 to 0.36y of run-up.
        var recorder = Started();

        recorder.Sample(new Vector3(0.33f, 0, 0), jumping: true, stillFrom: Vector3.Zero);

        var takeoff = recorder.Points[^1];
        Assert.Equal(Vector3.Zero, takeoff.At);
        Assert.Equal(0.22f, takeoff.RunUp, 3);
    }

    [Fact]
    public void The_last_spot_stood_on_is_remembered_for_a_while()
    {
        var stillness = new Stillness();
        var t = new DateTime(2026, 12, 22, 2, 0, 0, DateTimeKind.Utc);
        stillness.Update(t, new Vector3(0, 0, 0));
        stillness.Update(t.AddMilliseconds(16), new Vector3(0.001f, 0, 0)); // still
        stillness.Update(t.AddMilliseconds(32), new Vector3(0.02f, 0, 0));  // moving

        Assert.Equal(new Vector3(0.001f, 0, 0), stillness.StoodOn(t.AddMilliseconds(32), TimeSpan.FromMilliseconds(500)));
        Assert.Null(stillness.StoodOn(t.AddMilliseconds(700), TimeSpan.FromMilliseconds(500)));
    }
}
