using System;
using System.Collections.Generic;
using System.Linq;

namespace TouristAuto.Domain;

/// <summary>A vista still to do, as the planner sees it.</summary>
/// <param name="Index">0-based index.</param>
/// <param name="Zone">Territory id.</param>
public sealed record TourVista(int Index, uint Zone, VistaConditions Conditions)
{
    /// <summary>Time its jump puzzle takes, once at its start.</summary>
    public TimeSpan PuzzleTime { get; init; }

    /// <summary>Index of the vista whose jump puzzle leads to this one's start.</summary>
    public int? After { get; init; }

    /// <summary>Times it failed in this tour: the vistas that can wait go from the lowest to the highest.</summary>
    public int Rank { get; init; }

    /// <summary>The vistas that can wait go from the lowest to the highest, before the zone counts.</summary>
    public int Priority { get; init; }
}

/// <summary>What to do next, and when to leave for it (not before now).</summary>
/// <param name="Window">The window aimed at, or null for a vista without time or weather.</param>
public sealed record TourStep(TourVista Vista, DateTimeOffset LeaveAt, DateTimeOffset ArriveAt, AvailabilityWindow? Window);

/// <summary>
/// Chooses the next vista of a tour. The order hardly changes the length of a whole tour (simulated on 26/12/2026:
/// about 39 h for the 340 whatever the order, the last rare window decides), so the rules stay simple:
/// open windows first, the rarest before the others; then the vistas that can wait, zone by zone; and never a trip that
/// would make a rarer window be missed.
/// </summary>
public sealed class TourPlanner(TripEstimate trips)
{
    /// <summary>The player gets there this long before the window opens.</summary>
    public static readonly TimeSpan Early = TimeSpan.FromMinutes(1);

    /// <summary>The player gets there at least this long before the window closes.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(30);

    /// <summary>Emote and check, before leaving for the next one.</summary>
    private static readonly TimeSpan EmoteTime = TimeSpan.FromSeconds(5);

    private readonly Dictionary<int, Windows> _windows = [];

    /// <param name="zone">Territory the player is in.</param>
    /// <param name="justDone">Index of the vista done right before, if the player is still there.</param>
    /// <returns>Null when nothing is left that can ever be done.</returns>
    public TourStep? Next(IReadOnlyCollection<TourVista> remaining, DateTimeOffset now, uint zone, int? justDone)
    {
        var steps = remaining
            .Where(v => v.After is not { } after || remaining.All(o => o.Index != after))
            .Select(v => StepTo(v, now, zone))
            .OfType<TourStep>()
            .ToList();
        var ready = steps.Where(s => s.LeaveAt <= now).ToList();
        if (justDone is { } done && ready.FirstOrDefault(s => s.Vista.After == done) is { } follow)
        {
            return follow;
        }

        var timed = steps.Where(s => s.Window is not null).ToList();
        var choices = ready.Where(s => s.Window is not null)
            .OrderByDescending(Rarity)
            .ThenByDescending(s => s.Vista.Zone == zone)
            .ThenBy(s => s.Vista.Index)
            .Concat(ready.Where(s => s.Window is null)
                .OrderBy(s => s.Vista.Rank)
                .ThenBy(s => s.Vista.Priority)
                .ThenByDescending(s => s.Vista.Zone == zone)
                .ThenBy(s => s.Vista.Index));
        foreach (var choice in choices)
        {
            if (!timed.Any(other => MakesMiss(choice, other)))
            {
                return choice;
            }
        }

        // Nothing to do now, or everything would make a rarer window be missed: that one is seconds away.
        return steps.Where(s => s.LeaveAt > now).MinBy(s => s.LeaveAt);
    }

    /// <summary>Wrong data: the vista would be waited for without end.</summary>
    public bool NeverOpens(TourVista vista, DateTimeOffset now) =>
        !vista.Conditions.IsUnconditional && WindowsOf(vista, now).At(now) is null;

    private TourStep? StepTo(TourVista vista, DateTimeOffset now, uint zone)
    {
        var trip = trips.Of(vista.Zone == zone) + vista.PuzzleTime;
        if (vista.Conditions.IsUnconditional)
        {
            return new TourStep(vista, now, now + trip, null);
        }

        var windows = WindowsOf(vista, now);
        var window = windows.At(now);
        while (window is { } tooShort && now + trip > tooShort.End - Margin)
        {
            window = windows.At(tooShort.End);
        }

        if (window is not { } aimed)
        {
            return null;
        }

        var leave = aimed.Start - Early - trip;
        leave = leave > now ? leave : now;
        return new TourStep(vista, leave, leave + trip, aimed);
    }

    /// <summary>When the vista can be done again if this window is missed: the later, the rarer.</summary>
    private DateTimeOffset Rarity(TourStep step) =>
        step.Window is { } window
            ? WindowsOf(step.Vista, window.Start).At(window.End)?.Start ?? DateTimeOffset.MaxValue
            : DateTimeOffset.MinValue;

    private bool MakesMiss(TourStep choice, TourStep other)
    {
        if (choice.Vista.Index == other.Vista.Index || other.Window is not { } window || Rarity(other) <= Rarity(choice))
        {
            return false;
        }

        var done = choice.Window is { } own && own.Start > choice.ArriveAt ? own.Start : choice.ArriveAt;
        var arrival = done + EmoteTime + trips.Of(other.Vista.Zone == choice.Vista.Zone) + other.Vista.PuzzleTime;
        return arrival > window.End - Margin;
    }

    private Windows WindowsOf(TourVista vista, DateTimeOffset from)
    {
        if (!_windows.TryGetValue(vista.Index, out var windows) || from < windows.From || windows.Conditions != vista.Conditions)
        {
            _windows[vista.Index] = windows = new Windows(vista.Conditions, from);
        }

        return windows;
    }

    /// <summary>The windows of a vista from a moment on, looked for once and only as far as asked.</summary>
    private sealed class Windows(VistaConditions conditions, DateTimeOffset from)
    {
        private readonly List<AvailabilityWindow> _found = [];
        private bool _noMore;

        public VistaConditions Conditions => conditions;

        public DateTimeOffset From => from;

        /// <summary>The window open at that moment, otherwise the next one.</summary>
        public AvailabilityWindow? At(DateTimeOffset moment)
        {
            while (!_noMore && (_found.Count == 0 || _found[^1].End <= moment))
            {
                if (conditions.FindWindow(_found.Count == 0 ? from : _found[^1].End) is { } window)
                {
                    _found.Add(window);
                }
                else
                {
                    _noMore = true;
                }
            }

            foreach (var window in _found)
            {
                if (window.End > moment)
                {
                    return window;
                }
            }

            return null;
        }
    }
}
