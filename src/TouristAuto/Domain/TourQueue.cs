using System;
using System.Collections.Generic;

namespace TouristAuto.Domain;

/// <summary>Vistas of one tour (0-based indices, in order) and how each went.</summary>
public sealed class TourQueue(IReadOnlyList<int> indices, string label)
{
    private readonly List<TourResult> _results = [];
    private int _next;

    public string Label => label;

    public int? Current { get; private set; }

    public int Total => indices.Count;

    public int Done => _results.Count;

    public IReadOnlyList<TourResult> Results => _results;

    public bool IsFinished => _next >= indices.Count && Current is null;

    /// <summary>Next vista index, or <c>null</c> when the tour is over.</summary>
    public int? MoveNext()
    {
        Current = _next < indices.Count ? indices[_next++] : null;
        return Current;
    }

    public void Record(TourResult result) => _results.Add(result);
}

/// <summary>How a tour wants its trips done. A trip started by hand has none of it.</summary>
/// <param name="WaitForOpening">Arrived a little early: wait there for the time or weather instead of ending the trip.</param>
/// <param name="FollowWindow">A replay follows time and weather too (test bench).</param>
public sealed record TripRules(bool WaitForOpening, bool FollowWindow)
{
    /// <summary>Longest wait at the vista point. The planner aims at one minute, a quick trip may be earlier.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(5);

    /// <summary>The clocks of the PC and of the server may differ a little: no emote right at the opening.</summary>
    public static readonly TimeSpan AfterOpening = TimeSpan.FromSeconds(3);
}

public static class TourPolicy
{
    /// <summary>
    /// Why a vista is skipped before travelling there, or <c>null</c> to go. A vista the game already logged is a
    /// replay only when simulated, and a replay ignores time and weather. A simulated vista this character never
    /// logged is a real attempt.
    /// </summary>
    /// <param name="replayLogged">Logged vistas are replayed too ("Run all" of the jump puzzles).</param>
    public static string? PreCheck(bool loggedByGame, bool simulated, bool unlockedInGame, bool availableNow, bool replayLogged = false)
    {
        if (loggedByGame)
        {
            return simulated || replayLogged ? null : "already logged";
        }

        if (!unlockedInGame)
        {
            return "locked";
        }

        return availableNow ? null : "not available now (time/weather)";
    }

    /// <summary>Longest travel allowed before giving up: 90 s, plus 0.5 s per yalm of straight-line distance.</summary>
    public static TimeSpan TravelBudget(float distance) => TimeSpan.FromSeconds(90 + (0.5 * distance));

    /// <summary>Combat, duty, cutscene or the Stop button end the whole tour; anything else moves on.</summary>
    public static bool ShouldContinue(TourOutcome outcome) => outcome is not (TourOutcome.Interrupted or TourOutcome.Stopped);
}
