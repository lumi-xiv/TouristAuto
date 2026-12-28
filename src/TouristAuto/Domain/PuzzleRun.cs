using System.Collections.Generic;
using System.Linq;

namespace TouristAuto.Domain;

/// <summary>Rules and summary of "Run all" in the "Jump puzzles" window.</summary>
public static class PuzzleRun
{
    /// <summary>
    /// Why a puzzle is skipped because of the one it starts from, or <c>null</c> to go. Going anyway would mean doing
    /// all the jumps of the failed one again.
    /// </summary>
    /// <param name="after">Number of the vista it starts from, if any.</param>
    public static string? SkipAfter(int? after, IReadOnlyList<TourResult> results) =>
        after is { } number && results.Any(r => r.Number == number && r.Outcome == TourOutcome.Failed)
            ? $"after #{number:000}, which failed"
            : null;

    /// <returns>"6 of 7 done, after a retry: #165, failed at #263".</returns>
    /// <param name="total">Puzzles the run was started with.</param>
    public static string Summary(IReadOnlyList<TourResult> results, int total)
    {
        var done = results.Where(r => r.Outcome is TourOutcome.Logged or TourOutcome.SimulatedOk).ToList();
        return $"{done.Count} of {total} done"
               + List("after a retry:", done.Where(r => r.Setbacks is { Count: > 0 }))
               + Part("failed at", TourOutcome.Failed)
               + Part("skipped", TourOutcome.Skipped)
               + Part("stopped at", TourOutcome.Stopped, TourOutcome.Interrupted);

        string Part(string label, params TourOutcome[] outcomes) => List(label, results.Where(r => outcomes.Contains(r.Outcome)));

        static string List(string label, IEnumerable<TourResult> which)
        {
            var numbers = which.Select(r => $"#{r.Number:000}").ToList();
            return numbers.Count == 0 ? string.Empty : $", {label} {string.Join(", ", numbers)}";
        }
    }
}
