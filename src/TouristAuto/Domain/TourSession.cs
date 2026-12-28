using System;
using System.Collections.Generic;
using System.Linq;

namespace TouristAuto.Domain;

public enum TourMove
{
    Continue,

    /// <summary>Wait for the end of a fight or a cutscene, then go on.</summary>
    WaitForCalm,

    End,
}

/// <summary>
/// What is left of a tour and how each vista went. A failed vista is tried again later, but never without end; what
/// concerns the player more than the vista (knocked out, duty, Stop) ends the tour and leaves the vista to do.
/// </summary>
public sealed class TourSession
{
    public const int MaxTries = 2;
    public const int MaxClosed = 3;
    public const int MaxIncidents = 2;
    public const int MaxFailuresInARow = 5;

    private readonly List<int> _remaining;
    private readonly List<TourResult> _results = [];
    private readonly List<TourResult> _gaveUp = [];
    private readonly Dictionary<int, int> _failures = [];
    private readonly Dictionary<int, int> _closed = [];
    private readonly Dictionary<int, int> _incidents = [];
    private readonly int _maxFailuresInARow;
    private int _failuresInARow;

    /// <param name="vistas">0-based indices.</param>
    public TourSession(IEnumerable<int> vistas, int maxFailuresInARow = MaxFailuresInARow)
    {
        _remaining = vistas.Distinct().ToList();
        _maxFailuresInARow = maxFailuresInARow;
    }

    public IReadOnlyCollection<int> Remaining => _remaining;

    /// <summary>Every try, in order.</summary>
    public IReadOnlyList<TourResult> Results => _results;

    public IReadOnlyList<TourResult> GaveUp => _gaveUp;

    public int Done { get; private set; }

    /// <summary>Times the vista failed in this tour.</summary>
    public int RankOf(int index) => _failures.GetValueOrDefault(index);

    /// <param name="endReason">Why the tour ends, with <see cref="TourMove.End"/>.</param>
    public TourMove Record(int index, TourResult result, out string? endReason)
    {
        endReason = null;
        _results.Add(result);
        switch (result.Outcome)
        {
            case TourOutcome.Logged or TourOutcome.SimulatedOk:
                _remaining.Remove(index);
                Done++;
                _failuresInARow = 0;
                return TourMove.Continue;

            case TourOutcome.PuzzleStart:
                Leave(index, result);
                return TourMove.Continue;

            case TourOutcome.Skipped:
                if (Count(_closed, index) >= MaxClosed)
                {
                    Leave(index, result);
                }

                return TourMove.Continue;

            case TourOutcome.Failed when result.Final:
                Leave(index, result);
                return TourMove.Continue;

            case TourOutcome.Failed:
                return Fail(index, result, TourMove.Continue, out endReason);

            case TourOutcome.Interrupted when result.Cause is Interruption.Combat or Interruption.Cutscene:
                return Count(_incidents, index) > MaxIncidents
                    ? Fail(index, result, TourMove.WaitForCalm, out endReason)
                    : TourMove.WaitForCalm;

            default:
                endReason = $"{result.Reason ?? result.Outcome.ToString().ToLowerInvariant()} at #{result.Number:000}";
                return TourMove.End;
        }
    }

    /// <summary>Not worth trying (it never opens, or it starts from a puzzle that failed).</summary>
    public void GiveUp(int index, TourResult result)
    {
        _results.Add(result);
        Leave(index, result);
    }

    /// <summary>Logged by the player meanwhile.</summary>
    public void Drop(int index) => _remaining.Remove(index);

    /// <returns>"12 logged, 1 replayed, gave up on #162, 27 left".</returns>
    public string Summary()
    {
        var parts = new List<string>();
        Add(TourOutcome.Logged, "logged");
        Add(TourOutcome.SimulatedOk, "replayed");
        if (_gaveUp.Count > 0)
        {
            parts.Add($"gave up on {string.Join(", ", _gaveUp.Select(r => $"#{r.Number:000}"))}");
        }

        if (parts.Count == 0)
        {
            parts.Add("nothing done");
        }

        if (_remaining.Count > 0)
        {
            parts.Add($"{_remaining.Count} left");
        }

        return string.Join(", ", parts);

        void Add(TourOutcome outcome, string label)
        {
            if (_results.Count(r => r.Outcome == outcome) is > 0 and var count)
            {
                parts.Add($"{count} {label}");
            }
        }
    }

    private TourMove Fail(int index, TourResult result, TourMove next, out string? endReason)
    {
        endReason = null;
        if (Count(_failures, index) >= MaxTries)
        {
            Leave(index, result);
        }

        if (++_failuresInARow < _maxFailuresInARow)
        {
            return next;
        }

        endReason = $"{_maxFailuresInARow} failures in a row";
        return TourMove.End;
    }

    private void Leave(int index, TourResult result)
    {
        _remaining.Remove(index);
        _gaveUp.Add(result);
    }

    private static int Count(Dictionary<int, int> counts, int index) => counts[index] = counts.GetValueOrDefault(index) + 1;
}
