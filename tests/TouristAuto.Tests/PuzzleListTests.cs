using System.Numerics;
using TouristAuto.Domain;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class PuzzleListTests
{
    private static PuzzleEntry Vista(int number, int? after = null, bool locked = false, bool route = true) =>
        new(PuzzleFamily.Vistas, VistaRouteName.Of(number), 1, number, $"Vista {number}", "Zone", PuzzleEnding.Emote, locked)
        {
            Points = route ? [new RoutePoint(Vector3.Zero, false)] : null,
            After = after is { } a ? VistaRouteName.Of(a) : null,
        };

    private static IEnumerable<int?> Order(params PuzzleEntry[] entries) => PuzzleList.RunOrder(entries).Select(e => e.Number);

    [Fact]
    public void Every_family_is_listed_even_empty() =>
        Assert.Equal(["Vistas", "Gold Saucer", "Event puzzles", "My puzzles"], PuzzleList.Groups([], showLocked: true).Select(g => g.Title));

    [Fact]
    public void Empty_families_say_so()
    {
        var groups = PuzzleList.Groups([Vista(35)], showLocked: true);

        Assert.Null(groups[0].EmptyText);
        Assert.Equal("Empty for now.", groups[1].EmptyText);
        Assert.Equal("Empty for now.", groups[2].EmptyText);
        Assert.Equal("Empty for now. You will be able to add your own here.", groups[3].EmptyText);
    }

    [Fact]
    public void Locked_puzzles_are_hidden_and_counted()
    {
        PuzzleEntry[] entries = [.. Enumerable.Range(1, 6).Select(n => Vista(n)), Vista(7, locked: true), Vista(8, locked: true)];

        var hidden = PuzzleList.Groups(entries, showLocked: false)[0];
        Assert.Equal((6, 2), (hidden.Entries.Count, hidden.HiddenLocked));
        var shown = PuzzleList.Groups(entries, showLocked: true)[0];
        Assert.Equal((8, 0), (shown.Entries.Count, shown.HiddenLocked));
    }

    [Fact]
    public void All_locked_is_not_empty()
    {
        PuzzleEntry[] entries = [.. Enumerable.Range(1, 8).Select(n => Vista(n, locked: true))];

        var group = PuzzleList.Groups(entries, showLocked: false)[0];
        Assert.Equal((0, 8), (group.Entries.Count, group.HiddenLocked));
        Assert.Null(group.EmptyText);
        Assert.Empty(PuzzleList.RunOrder(entries));
    }

    [Fact]
    public void Run_order_follows_the_numbers() => Assert.Equal([9, 35, 263], Order(Vista(263), Vista(9), Vista(35)));

    [Fact]
    public void A_puzzle_runs_right_after_the_one_it_depends_on() =>
        Assert.Equal([168, 195, 170], Order(Vista(168), Vista(170), Vista(195, after: 168)));

    [Fact]
    public void A_puzzle_waits_for_the_one_it_depends_on_even_with_a_lower_number() =>
        Assert.Equal([10, 200, 5], Order(Vista(5, after: 200), Vista(10), Vista(200)));

    [Fact]
    public void A_puzzle_whose_lead_is_not_listed_keeps_its_place() =>
        Assert.Equal([195, 205], Order(Vista(205), Vista(195, after: 168)));

    [Fact]
    public void Looping_puzzles_are_all_kept_once() =>
        Assert.Equal([3, 1, 2], Order(Vista(1, after: 2), Vista(2, after: 1), Vista(3)));

    [Fact]
    public void Without_a_route_or_locked_does_not_run() =>
        Assert.Equal([9], Order(Vista(9), Vista(300, route: false), Vista(35, locked: true)));
}
