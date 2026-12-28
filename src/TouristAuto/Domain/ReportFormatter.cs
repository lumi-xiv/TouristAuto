using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TouristAuto.Domain;

/// <summary>Plain-text report, meant to be pasted in a message or an issue.</summary>
public static class ReportFormatter
{
    public static string Format(ReportHeader header, IReadOnlyList<TourResult> tour, IReadOnlyList<DryRunEntry> dryRun, IReadOnlyList<ReportEntry> log,
        IReadOnlyList<CheckEntry>? checks = null)
    {
        var text = new StringBuilder();
        text.AppendLine("TouristAuto report");
        text.AppendLine($"Plugin {header.PluginVersion} | Dalamud {header.DalamudVersion} | Game {header.GameVersion} | Zone {header.Zone} | "
                        + header.Time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));

        if (tour.Count > 0)
        {
            text.AppendLine().AppendLine($"== Tour ({tour.Count}) ==").AppendLine(Summary(tour));
            foreach (var result in tour)
            {
                text.AppendLine(Line(result));
            }
        }

        if (dryRun.Count > 0)
        {
            var problems = dryRun.Count(e => e.Problem is not null);
            text.AppendLine().AppendLine($"== Dry run ({dryRun.Count}, {problems} problems) ==");
            foreach (var entry in dryRun.OrderBy(e => e.Problem is null).ThenBy(e => e.Number))
            {
                text.AppendLine(Line(entry));
            }
        }

        if (checks is { Count: > 0 })
        {
            text.AppendLine().AppendLine($"== Checks ({Proven(checks)}/{checks.Count}) ==").AppendLine(Summary(checks));
            foreach (var problem in Problems(checks))
            {
                text.AppendLine(problem);
            }
        }

        if (log.Count > 0)
        {
            text.AppendLine().AppendLine($"== Log ({log.Count}) ==");
            foreach (var entry in log)
            {
                text.AppendLine(Line(entry));
            }
        }

        return text.ToString();
    }

    /// <summary>"failed" counts failures, interruptions and stops.</summary>
    public static string Summary(IReadOnlyCollection<TourResult> tour)
    {
        int Count(params TourOutcome[] outcomes) => tour.Count(r => outcomes.Contains(r.Outcome));
        return $"Logged {Count(TourOutcome.Logged)}, simulated {Count(TourOutcome.SimulatedOk)}, puzzle {Count(TourOutcome.PuzzleStart)}, "
               + $"skipped {Count(TourOutcome.Skipped)}, failed {Count(TourOutcome.Failed, TourOutcome.Interrupted, TourOutcome.Stopped)}";
    }

    public static int Proven(IEnumerable<CheckEntry> checks) => checks.Count(c => c.Status.State is CheckState.Verified or CheckState.Checked);

    public static string Summary(IReadOnlyCollection<CheckEntry> checks)
    {
        int Count(CheckState state) => checks.Count(c => c.Status.State == state);
        return $"{Proven(checks)} of {checks.Count} proven: {Count(CheckState.Verified)} logged by the game, {Count(CheckState.Checked)} replayed in the zone. "
               + $"{Count(CheckState.ToFix)} to fix, {Count(CheckState.Unknown)} not checked.";
    }

    /// <summary>One line per vista whose last trip failed, those to fix first.</summary>
    public static IEnumerable<string> Problems(IEnumerable<CheckEntry> checks) => checks
        .Where(c => c.Status.Problem is not null)
        .OrderBy(c => c.Status.State != CheckState.ToFix)
        .ThenBy(c => c.Number)
        .Select(c =>
        {
            var state = c.Status.State == CheckState.ToFix ? "to fix" : "verified, but the last trip failed";
            var day = c.Status.ProblemAt?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return $"#{c.Number:000} {c.Name}: {state}, {day}: {c.Status.Problem}";
        });

    public static string Line(TourResult r)
    {
        var where = r.Outcome is TourOutcome.Failed or TourOutcome.Interrupted or TourOutcome.Stopped ? $" at {r.Step}" : string.Empty;
        var line = $"#{r.Number:000} {r.Outcome}{where} ({DurationFormat.Compact(r.Duration)})";
        if (r.Setbacks is { Count: > 0 } setbacks)
        {
            line += $", after {setbacks.Count} {(setbacks.Count == 1 ? "retry" : "retries")} ({string.Join(", ", setbacks)})";
        }

        return r.Reason is { } reason ? $"{line}: {reason}" : line;
    }

    public static string Line(DryRunEntry e)
    {
        var line = $"#{e.Number:000} {e.Name} | {e.Zone} | {e.Route} | {e.Access} | {e.Position}";
        if (e.Puzzle is { } puzzle)
        {
            line += $" | puzzle: {puzzle}";
        }

        if (e.Problem is { } problem)
        {
            line += $" | PROBLEM: {problem}";
        }

        return line;
    }

    public static string Line(ReportEntry e)
    {
        var level = e.Level switch
        {
            ReportLevel.Warning => "WRN",
            ReportLevel.Error => "ERR",
            _ => "INF",
        };
        return $"{e.Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)} {level} [{e.Source}] {e.Message}";
    }
}
