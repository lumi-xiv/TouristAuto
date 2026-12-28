using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class ReportTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 1, 16, 59, TimeSpan.Zero);

    private static readonly ReportHeader Header = new("0.2.0.0", "15.0.4.3", "2026.12.01.0000.0000", "Kugane", Now);

    private static DryRunEntry Entry(int number, string? problem) =>
        new(number, $"Vista {number}", "Zone", "Teleport", "walk", "game", null, problem);

    [Fact]
    public void Oldest_entries_are_dropped_beyond_capacity()
    {
        var log = new ReportLog(capacity: 3);
        for (var i = 1; i <= 5; i++)
        {
            log.Add(ReportLevel.Info, "Test", $"m{i}", Now);
        }

        Assert.Equal(["m3", "m4", "m5"], log.Snapshot().Select(e => e.Message));
    }

    [Fact]
    public void Warning_count_includes_errors()
    {
        var log = new ReportLog();
        log.Add(ReportLevel.Info, "Test", "i", Now);
        log.Add(ReportLevel.Warning, "Test", "w1", Now);
        log.Add(ReportLevel.Warning, "Test", "w2", Now);
        log.Add(ReportLevel.Error, "Test", "e", Now);

        Assert.Equal(3, log.WarningCount);
    }

    [Fact]
    public void Tour_line_with_and_without_reason()
    {
        Assert.Equal("#168 Failed at Moving (01:12): stuck",
            ReportFormatter.Line(new TourResult(168, "Shiokaze Hostelry", TourOutcome.Failed, "Moving", TimeSpan.FromSeconds(72), "stuck")));
        Assert.Equal("#009 Logged (02:05)",
            ReportFormatter.Line(new TourResult(9, "Gridania", TourOutcome.Logged, "Verifying", TimeSpan.FromSeconds(125), null)));
    }

    [Fact]
    public void Tour_line_tells_the_retries()
    {
        var once = new TourResult(165, "A", TourOutcome.SimulatedOk, "check", TimeSpan.FromSeconds(83), null, ["fell after point 14"]);
        Assert.Equal("#165 SimulatedOk (01:23), after 1 retry (fell after point 14)", ReportFormatter.Line(once));

        var failed = new TourResult(165, "A", TourOutcome.Failed, "jump puzzle", TimeSpan.FromSeconds(83), "fell again",
            ["fell after point 14", "stuck after point 9"]);
        Assert.Equal("#165 Failed at jump puzzle (01:23), after 2 retries (fell after point 14, stuck after point 9): fell again", ReportFormatter.Line(failed));
    }

    [Fact]
    public void Dry_run_line_format()
    {
        var entry = new DryRunEntry(168, "Shiokaze Hostelry", "Kugane", "Kugane", "walk", "data", "start known", null);
        Assert.Equal("#168 Shiokaze Hostelry | Kugane | Kugane | walk | data | puzzle: start known", ReportFormatter.Line(entry));
        Assert.EndsWith(" | PROBLEM: no route", ReportFormatter.Line(entry with { Problem = "no route" }));
    }

    [Fact]
    public void Dry_run_lists_problems_first()
    {
        var text = ReportFormatter.Format(Header, [], [Entry(1, null), Entry(168, "no route")], []);

        Assert.Contains("== Dry run (2, 1 problems) ==", text);
        Assert.True(text.IndexOf("#168", StringComparison.Ordinal) < text.IndexOf("#001", StringComparison.Ordinal));
    }

    [Fact]
    public void Empty_sections_are_omitted()
    {
        var text = ReportFormatter.Format(Header, [], [Entry(1, null)], []);

        Assert.StartsWith("TouristAuto report", text);
        Assert.Contains("Plugin 0.2.0.0 | Dalamud 15.0.4.3 | Game 2026.12.01.0000.0000 | Zone Kugane | 2026-12-20T01:16:59Z", text);
        Assert.DoesNotContain("== Tour", text);
        Assert.DoesNotContain("== Log", text);
    }

    [Fact]
    public void Tour_section_has_a_summary_line()
    {
        TourResult R(TourOutcome outcome) => new(1, "V", outcome, "Moving", TimeSpan.Zero, null);
        var tour = new[] { R(TourOutcome.Logged), R(TourOutcome.SimulatedOk), R(TourOutcome.SimulatedOk), R(TourOutcome.PuzzleStart), R(TourOutcome.Failed) };

        var text = ReportFormatter.Format(Header, tour, [], []);

        Assert.Contains("== Tour (5) ==", text);
        Assert.Contains("Logged 1, simulated 2, puzzle 1, skipped 0, failed 1", text);
        Assert.Equal("Logged 1, simulated 2, puzzle 1, skipped 0, failed 1", ReportFormatter.Summary(tour));
    }

    private static readonly DateTimeOffset Noon = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private static readonly CheckEntry[] Checks =
    [
        new(1, "Barracuda Piers", new CheckStatus(CheckState.Unknown, null, null, null, null)),
        new(38, "Pillars", new CheckStatus(CheckState.ToFix, null, null, "stuck 6y away", Noon)),
        new(47, "Fogfens", new CheckStatus(CheckState.Checked, Noon, 0.75f, null, null)),
        new(210, "The Ruby Sea", new CheckStatus(CheckState.Verified, Noon, 1.04f, "no path", Noon)),
        new(212, "Shisui", new CheckStatus(CheckState.Verified, Noon, 0.87f, null, null)),
    ];

    [Fact]
    public void Checks_are_counted_by_state() =>
        Assert.Equal("3 of 5 proven: 2 logged by the game, 1 replayed in the zone. 1 to fix, 1 not checked.", ReportFormatter.Summary(Checks));

    [Fact]
    public void Only_failed_trips_have_a_check_line()
    {
        Assert.Equal(
            ["#038 Pillars: to fix, 2026-12-26: stuck 6y away", "#210 The Ruby Sea: verified, but the last trip failed, 2026-12-26: no path"],
            ReportFormatter.Problems(Checks));
    }

    [Fact]
    public void The_report_has_the_checks_that_failed()
    {
        var text = ReportFormatter.Format(Header, [], [], [], Checks);

        Assert.Contains("== Checks (3/5) ==", text);
        Assert.Contains("3 of 5 proven", text);
        Assert.Contains("#038 Pillars: to fix", text);
        Assert.DoesNotContain("#047", text);
    }

    [Fact]
    public void Log_line_format()
    {
        var line = ReportFormatter.Line(new ReportEntry(Now, ReportLevel.Warning, "Navigator", "#168: stuck"));
        Assert.EndsWith("WRN [Navigator] #168: stuck", line);
    }
}
