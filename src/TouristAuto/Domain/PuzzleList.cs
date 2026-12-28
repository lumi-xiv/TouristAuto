using System.Collections.Generic;
using System.Linq;
using TouristAuto.Routes;

namespace TouristAuto.Domain;

/// <summary>Where a jump puzzle comes from. Only vistas have any yet.</summary>
public enum PuzzleFamily
{
    Vistas,
    GoldSaucer,

    /// <summary>Built by the game for a seasonal event, gone when it ends.</summary>
    Events,
    Mine,
}

/// <summary>What is done at the end of the route.</summary>
public enum PuzzleEnding
{
    Emote,
    Arrival,
}

/// <summary>
/// One line of the "Jump puzzles" window. Nothing here is particular to vistas: a puzzle is a route name, a zone and
/// a title, so that other families can be added.
/// </summary>
public sealed record PuzzleEntry(
    PuzzleFamily Family,
    string RouteName,
    uint Territory,
    int? Number,
    string Title,
    string Zone,
    PuzzleEnding Ending,
    bool Locked)
{
    /// <summary>The route used now (local first), or null when none is recorded.</summary>
    public IReadOnlyList<RoutePoint>? Points { get; init; }

    /// <summary>Fingerprint of <see cref="Points"/>, for the count of tries.</summary>
    public string? Fingerprint { get; init; }

    /// <summary>Who made the route and its check (<see cref="RouteCredit.Line"/>).</summary>
    public string? Credit { get; init; }

    /// <summary>Name of the route whose end is the start of this one.</summary>
    public string? After { get; init; }

    public string? Guide { get; init; }

    /// <summary>Why the local route was set aside, if it was.</summary>
    public string? Problem { get; init; }

    public bool HasRoute => Points is { Count: > 0 };
}

/// <param name="HiddenLocked">Locked puzzles left out of <paramref name="Entries"/>.</param>
/// <param name="EmptyText">What to say when the family has no puzzle at all, null otherwise.</param>
public sealed record PuzzleGroup(PuzzleFamily Family, string Title, IReadOnlyList<PuzzleEntry> Entries, int HiddenLocked, string? EmptyText);

public static class PuzzleList
{
    /// <summary>Every family, empty ones included.</summary>
    public static IReadOnlyList<PuzzleGroup> Groups(IReadOnlyList<PuzzleEntry> entries, bool showLocked) =>
    [
        Group(entries, showLocked, PuzzleFamily.Vistas, "Vistas", "Empty for now."),
        Group(entries, showLocked, PuzzleFamily.GoldSaucer, "Gold Saucer", "Empty for now."),
        Group(entries, showLocked, PuzzleFamily.Events, "Event puzzles", "Empty for now."),
        Group(entries, showLocked, PuzzleFamily.Mine, "My puzzles", "Empty for now. You will be able to add your own here."),
    ];

    /// <summary>
    /// The puzzles "Run all" does: unlocked, with a route, by number, each one right after the puzzle it starts from.
    /// </summary>
    public static IReadOnlyList<PuzzleEntry> RunOrder(IReadOnlyList<PuzzleEntry> entries)
    {
        var todo = entries.Where(e => e.HasRoute && !e.Locked).OrderBy(e => e.Number ?? int.MaxValue).ToList();
        var names = todo.Select(e => e.RouteName).ToHashSet();
        var placed = new HashSet<string>();
        var order = new List<PuzzleEntry>();

        foreach (var entry in todo.Where(e => e.After is null || !names.Contains(e.After)))
        {
            Place(entry);
        }

        // What is left waits for itself (a loop, reported elsewhere): kept anyway.
        foreach (var entry in todo)
        {
            Place(entry);
        }

        return order;

        void Place(PuzzleEntry entry)
        {
            if (!placed.Add(entry.RouteName))
            {
                return;
            }

            order.Add(entry);
            foreach (var next in todo.Where(e => e.After == entry.RouteName))
            {
                Place(next);
            }
        }
    }

    private static PuzzleGroup Group(IReadOnlyList<PuzzleEntry> entries, bool showLocked, PuzzleFamily family, string title, string emptyText)
    {
        var all = entries.Where(e => e.Family == family).ToList();
        var shown = all.Where(e => showLocked || !e.Locked).ToList();
        return new PuzzleGroup(family, title, shown, all.Count - shown.Count, all.Count == 0 ? emptyText : null);
    }
}
