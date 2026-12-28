using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class UnstuckTrackerTests
{
    private static TimeSpan T(double seconds) => TimeSpan.FromSeconds(seconds);

    private static UnstuckTracker Started()
    {
        var tracker = UnstuckTracker.CreateDefault();
        tracker.Reset(Vector3.Zero, T(0));
        return tracker;
    }

    [Fact]
    public void Moving_steadily_never_acts()
    {
        var tracker = Started();
        for (var i = 1; i <= 30; i++)
        {
            Assert.Equal(UnstuckAction.None, tracker.Sample(new Vector3(i, 0, 0), T(i)));
        }
    }

    [Fact]
    public void Stalled_alternates_jump_then_recalculate()
    {
        var tracker = Started();
        Assert.Equal(UnstuckAction.Jump, tracker.Sample(Vector3.Zero, T(1)));
        Assert.Equal(UnstuckAction.Recalculate, tracker.Sample(Vector3.Zero, T(2)));
        Assert.Equal(UnstuckAction.Jump, tracker.Sample(Vector3.Zero, T(3)));
    }

    [Fact]
    public void Gives_up_after_max_attempts()
    {
        var tracker = Started();
        for (var i = 1; i <= 6; i++)
        {
            Assert.NotEqual(UnstuckAction.GiveUp, tracker.Sample(Vector3.Zero, T(i)));
        }

        Assert.Equal(UnstuckAction.GiveUp, tracker.Sample(Vector3.Zero, T(7)));
    }

    [Fact]
    public void Progress_resets_attempts()
    {
        var tracker = Started();
        tracker.Sample(Vector3.Zero, T(1));
        tracker.Sample(Vector3.Zero, T(2));

        Assert.Equal(UnstuckAction.None, tracker.Sample(new Vector3(5, 0, 0), T(3)));
        Assert.Equal(0, tracker.Attempts);
    }

    [Fact]
    public void Samples_closer_than_interval_are_ignored()
    {
        var tracker = Started();
        Assert.Equal(UnstuckAction.None, tracker.Sample(Vector3.Zero, T(0.5)));
        Assert.Equal(0, tracker.Attempts);
    }

    [Fact]
    public void Gives_up_after_too_many_jumps_in_total()
    {
        // A jump that frees the player for one yalm, then stuck again: attempts keep resetting.
        var tracker = Started();
        var x = 0f;
        var time = 0;
        for (var jump = 1; jump <= 20; jump++)
        {
            Assert.Equal(UnstuckAction.Jump, tracker.Sample(new Vector3(x, 0, 0), T(++time)));
            x += 1f;
            Assert.Equal(UnstuckAction.None, tracker.Sample(new Vector3(x, 0, 0), T(++time)));
        }

        Assert.Equal(UnstuckAction.GiveUp, tracker.Sample(new Vector3(x, 0, 0), T(++time)));
        Assert.Equal(20, tracker.TotalJumps);
    }
}

public class UnstuckTrackerResetTests
{
    /// <summary>A jump, a new path, and stuck again where the new path starts, as at #259 (26/12/2026: 20 times in a row).</summary>
    /// <returns>New paths asked before giving up, or null if it never gave up.</returns>
    private static int? PathsBeforeGivingUp(Func<int, System.Numerics.Vector3> place, int rounds)
    {
        var tracker = UnstuckTracker.CreateDefault();
        tracker.Reset(place(0), TimeSpan.Zero);
        var time = 0;
        for (var paths = 0; paths < rounds; paths++)
        {
            var at = place(paths);
            tracker.ResetAttempts(at, TimeSpan.FromSeconds(time));
            Assert.Equal(UnstuckAction.Jump, tracker.Sample(at, TimeSpan.FromSeconds(++time)));
            if (tracker.Sample(at, TimeSpan.FromSeconds(++time)) == UnstuckAction.GiveUp)
            {
                return paths;
            }
        }

        return null;
    }

    [Fact]
    public void Gives_up_after_three_new_paths_from_the_same_place()
    {
        Assert.Equal(3, PathsBeforeGivingUp(_ => System.Numerics.Vector3.Zero, 20));
        // A yalm or two around the obstacle is the same place.
        Assert.Equal(3, PathsBeforeGivingUp(i => new System.Numerics.Vector3(i % 2 * 2f, 0, 0), 20));
    }

    [Fact]
    public void An_obstacle_further_on_starts_the_count_again() =>
        Assert.Null(PathsBeforeGivingUp(i => new System.Numerics.Vector3(i / 2 * 4f, 0, 0), 10));

    [Fact]
    public void A_new_trip_forgets_the_place()
    {
        var tracker = UnstuckTracker.CreateDefault();
        for (var trip = 0; trip < 5; trip++)
        {
            tracker.Reset(System.Numerics.Vector3.Zero, TimeSpan.FromSeconds(trip * 10));
            tracker.Sample(System.Numerics.Vector3.Zero, TimeSpan.FromSeconds((trip * 10) + 1));
            Assert.Equal(UnstuckAction.Recalculate, tracker.Sample(System.Numerics.Vector3.Zero, TimeSpan.FromSeconds((trip * 10) + 2)));
        }
    }

    [Fact]
    public void ResetAttempts_keeps_total_jumps()
    {
        var tracker = UnstuckTracker.CreateDefault();
        tracker.Reset(System.Numerics.Vector3.Zero, TimeSpan.Zero);
        tracker.Sample(System.Numerics.Vector3.Zero, TimeSpan.FromSeconds(1)); // jump
        tracker.Sample(System.Numerics.Vector3.Zero, TimeSpan.FromSeconds(2)); // recalculate

        tracker.ResetAttempts(new System.Numerics.Vector3(3, 0, 0), TimeSpan.FromSeconds(10));

        Assert.Equal(0, tracker.Attempts);
        Assert.Equal(1, tracker.TotalJumps);
        Assert.Equal(UnstuckAction.None, tracker.Sample(new System.Numerics.Vector3(3, 0, 0), TimeSpan.FromSeconds(10.5)));
    }
}
