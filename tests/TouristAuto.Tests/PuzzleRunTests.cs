using TouristAuto.Domain;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class PuzzleRunTests
{
    private static TourResult Result(int number, TourOutcome outcome) => new(number, "A", outcome, "check", TimeSpan.Zero, null);

    private static TourResult[] Done(int count) => [.. Enumerable.Range(1, count).Select(n => Result(n, n == 1 ? TourOutcome.Logged : TourOutcome.SimulatedOk))];

    [Fact]
    public void After_a_failure_the_next_one_is_skipped()
    {
        Assert.Equal("after #168, which failed", PuzzleRun.SkipAfter(168, [Result(168, TourOutcome.Failed)]));
        Assert.Null(PuzzleRun.SkipAfter(168, [Result(168, TourOutcome.SimulatedOk), Result(35, TourOutcome.Failed)]));
        Assert.Null(PuzzleRun.SkipAfter(168, []));
        Assert.Null(PuzzleRun.SkipAfter(null, [Result(168, TourOutcome.Failed)]));
    }

    [Fact]
    public void Summary_tells_what_failed()
    {
        Assert.Equal("7 of 7 done", PuzzleRun.Summary(Done(7), 7));
        Assert.Equal("6 of 7 done, failed at #263", PuzzleRun.Summary([.. Done(6), Result(263, TourOutcome.Failed)], 7));
        Assert.Equal("4 of 7 done, failed at #009, #035, #263",
            PuzzleRun.Summary([.. Done(4), Result(9, TourOutcome.Failed), Result(35, TourOutcome.Failed), Result(263, TourOutcome.Failed)], 7));
        Assert.Equal("5 of 7 done, failed at #168, skipped #195",
            PuzzleRun.Summary([.. Done(5), Result(168, TourOutcome.Failed), Result(195, TourOutcome.Skipped)], 7));
        Assert.Equal("2 of 7 done, failed at #009, stopped at #165",
            PuzzleRun.Summary([.. Done(2), Result(9, TourOutcome.Failed), Result(165, TourOutcome.Stopped)], 7));
        Assert.Equal("0 of 7 done, stopped at #165", PuzzleRun.Summary([Result(165, TourOutcome.Interrupted)], 7));
    }

    [Fact]
    public void Summary_tells_what_needed_a_retry()
    {
        var retried = Result(165, TourOutcome.SimulatedOk) with { Setbacks = ["fell after point 14"] };
        var failed = Result(263, TourOutcome.Failed) with { Setbacks = ["fell after point 45"] };

        Assert.Equal("8 of 8 done, after a retry: #165", PuzzleRun.Summary([.. Done(7), retried], 8));
        Assert.Equal("7 of 8 done, after a retry: #165, failed at #263", PuzzleRun.Summary([.. Done(6), retried, failed], 8));
    }

    [Fact]
    public void Tally_text()
    {
        Assert.Equal("14/15", PuzzleText.Tally(new RouteTallyEntry { Tries = 15, Successes = 14 }));
        Assert.Equal("not tried", PuzzleText.Tally(null));
    }

    [Fact]
    public void Tally_details()
    {
        var entry = new RouteTallyEntry { Tries = 15, Successes = 14, LastTry = new DateTimeOffset(new DateTime(2026, 12, 24, 2, 41, 0, DateTimeKind.Local)), LastFailedAfter = 7 };

        Assert.Equal("15 full tries, 14 reached the end. Last try 24/12/2026 02:41. Last failure after point 7.", PuzzleText.TallyDetails(entry));
        entry.LastFailedAfter = 0;
        Assert.EndsWith(" Last failure before point 1.", PuzzleText.TallyDetails(entry));
        entry.LastFailedAfter = null;
        entry.Tries = entry.Successes = 1;
        Assert.Equal("1 full try, 1 reached the end. Last try 24/12/2026 02:41.", PuzzleText.TallyDetails(entry));
        Assert.Equal("No full try yet with this version of the route.", PuzzleText.TallyDetails(null));
    }
}
