using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class TourSessionTests
{
    private static TourResult Result(int index, TourOutcome outcome, Interruption cause = Interruption.None, string? reason = "why") =>
        new(index + 1, $"Vista {index}", outcome, "travel", TimeSpan.FromSeconds(30), reason, null, cause);

    private static TourMove Record(TourSession session, int index, TourOutcome outcome, Interruption cause = Interruption.None) =>
        session.Record(index, Result(index, outcome, cause), out _);

    [Theory]
    [InlineData(TourOutcome.Logged)]
    [InlineData(TourOutcome.SimulatedOk)]
    public void A_done_vista_leaves_the_tour(TourOutcome outcome)
    {
        var session = new TourSession([4, 5]);

        Assert.Equal(TourMove.Continue, Record(session, 4, outcome));
        Assert.Equal([5], session.Remaining);
        Assert.Equal(1, session.Done);
    }

    [Fact]
    public void A_failed_vista_is_tried_again_later_then_given_up()
    {
        var session = new TourSession([4, 5]);

        Assert.Equal(TourMove.Continue, Record(session, 4, TourOutcome.Failed));
        Assert.Contains(4, session.Remaining);
        Assert.Equal(1, session.RankOf(4));
        Assert.Equal(0, session.RankOf(5));
        Assert.Equal(TourMove.Continue, Record(session, 4, TourOutcome.Failed));
        Assert.DoesNotContain(4, session.Remaining);
        Assert.Equal(5, Assert.Single(session.GaveUp).Number);
    }

    [Fact]
    public void A_window_closed_on_arrival_is_not_a_failure_and_is_given_up_the_third_time()
    {
        var session = new TourSession([4]);

        Record(session, 4, TourOutcome.Skipped);
        Record(session, 4, TourOutcome.Skipped);
        Assert.Contains(4, session.Remaining);
        Assert.Equal(0, session.RankOf(4));
        Record(session, 4, TourOutcome.Skipped);
        Assert.Single(session.GaveUp);
    }

    [Theory]
    [InlineData(Interruption.Combat)]
    [InlineData(Interruption.Cutscene)]
    public void A_fight_or_a_cutscene_is_waited_out_twice_then_counts_as_a_failure(Interruption cause)
    {
        var session = new TourSession([4]);

        Assert.Equal(TourMove.WaitForCalm, Record(session, 4, TourOutcome.Interrupted, cause));
        Assert.Equal(TourMove.WaitForCalm, Record(session, 4, TourOutcome.Interrupted, cause));
        Assert.Equal(0, session.RankOf(4));
        Assert.Equal(TourMove.WaitForCalm, Record(session, 4, TourOutcome.Interrupted, cause));
        Assert.Equal(1, session.RankOf(4));
        Assert.Contains(4, session.Remaining);
    }

    [Theory]
    [InlineData(TourOutcome.Stopped, Interruption.None)]
    [InlineData(TourOutcome.Interrupted, Interruption.KnockedOut)]
    [InlineData(TourOutcome.Interrupted, Interruption.Duty)]
    [InlineData(TourOutcome.Interrupted, Interruption.LoggedOut)]
    [InlineData(TourOutcome.Interrupted, Interruption.DriverBusy)]
    [InlineData(TourOutcome.Interrupted, Interruption.None)]
    public void Anything_else_ends_the_tour_and_keeps_the_vista_for_later(TourOutcome outcome, Interruption cause)
    {
        var session = new TourSession([4]);

        Assert.Equal(TourMove.End, session.Record(4, Result(4, outcome, cause), out var why));
        Assert.Equal("why at #005", why);
        Assert.Contains(4, session.Remaining);
        Assert.Empty(session.GaveUp);
    }

    [Fact]
    public void A_vista_without_ground_in_its_zone_is_given_up_at_once()
    {
        // Trying again would not change it, and it says nothing about the next vistas: a check of all of them goes on.
        var session = new TourSession(Enumerable.Range(0, 8));
        for (var index = 0; index < 7; index++)
        {
            Assert.Equal(TourMove.Continue, session.Record(index, Result(index, TourOutcome.Failed) with { Final = true }, out _));
        }

        Assert.Equal([7], session.Remaining);
        Assert.Equal(7, session.GaveUp.Count);
    }

    [Fact]
    public void Five_failures_in_a_row_end_the_tour()
    {
        var session = new TourSession(Enumerable.Range(0, 9));
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(TourMove.Continue, Record(session, i, TourOutcome.Failed));
        }

        Assert.Equal(TourMove.End, session.Record(4, Result(4, TourOutcome.Failed), out var why));
        Assert.Equal("5 failures in a row", why);
    }

    [Fact]
    public void A_tour_that_looks_for_failures_can_take_more_of_them()
    {
        var session = new TourSession(Enumerable.Range(0, 20), maxFailuresInARow: 10);
        for (var i = 0; i < 9; i++)
        {
            Assert.Equal(TourMove.Continue, Record(session, i, TourOutcome.Failed));
        }

        Assert.Equal(TourMove.End, session.Record(9, Result(9, TourOutcome.Failed), out var why));
        Assert.Equal("10 failures in a row", why);
    }

    [Fact]
    public void A_success_starts_the_count_of_failures_again()
    {
        var session = new TourSession(Enumerable.Range(0, 9));
        for (var i = 0; i < 4; i++)
        {
            Record(session, i, TourOutcome.Failed);
        }

        Record(session, 8, TourOutcome.Logged);
        Assert.Equal(TourMove.Continue, Record(session, 5, TourOutcome.Failed));
    }

    [Fact]
    public void A_puzzle_left_to_the_player_is_not_done()
    {
        var session = new TourSession([4]);

        Assert.Equal(TourMove.Continue, Record(session, 4, TourOutcome.PuzzleStart));
        Assert.Equal(0, session.Done);
        Assert.Single(session.GaveUp);
    }

    [Fact]
    public void A_vista_the_player_logged_meanwhile_is_dropped()
    {
        var session = new TourSession([4, 5]);

        session.Drop(4);

        Assert.Equal([5], session.Remaining);
        Assert.Equal(0, session.Done);
        Assert.Empty(session.GaveUp);
    }

    [Fact]
    public void Every_try_is_kept_for_the_report()
    {
        var session = new TourSession([4]);
        Record(session, 4, TourOutcome.Failed);
        Record(session, 4, TourOutcome.Logged);

        Assert.Equal(2, session.Results.Count);
    }

    [Fact]
    public void Summary_tells_what_was_done_given_up_and_left()
    {
        var session = new TourSession([1, 2, 3, 4, 5]);
        Record(session, 1, TourOutcome.Logged);
        Record(session, 2, TourOutcome.SimulatedOk);
        Record(session, 3, TourOutcome.Failed);
        Record(session, 3, TourOutcome.Failed);

        Assert.Equal("1 logged, 1 replayed, gave up on #004, 2 left", session.Summary());
        Assert.Equal("nothing done, 1 left", new TourSession([1]).Summary());
    }
}
