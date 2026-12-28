using System.Numerics;
using System.Text.Json;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class ProgressionGatesTests
{
    // Ranges as read from the AdventureExPhase sheet (game data, 20/12/2026), plus Heavensward.
    private static readonly ProgressionGates Gates = new(
    [
        new QuestGate(80, 141, 67643, "Sights of the North"),
        new QuestGate(142, 203, 68456, "Sights of Crimson and Dawn"),
        new QuestGate(204, 248, 69140, "Sights of the First"),
        new QuestGate(249, 294, 69710, "Sights of the End"),
    ]);

    [Theory]
    [InlineData(0, GateKind.None)]
    [InlineData(19, GateKind.None)]
    [InlineData(20, GateKind.ArrFirstTwenty)]
    [InlineData(79, GateKind.ArrFirstTwenty)]
    [InlineData(80, GateKind.Quest)]
    [InlineData(294, GateKind.Quest)]
    [InlineData(339, GateKind.None)]
    public void Gate_kind_by_index(int index, GateKind expected)
    {
        Assert.Equal(expected, Gates.For(index).Kind);
    }

    [Fact]
    public void Vista_250_belongs_to_endwalker()
    {
        // TouristMod used index 250 as the first Endwalker one: off by one, #250 was gated by the Shadowbringers quest.
        Assert.Equal(69710u, Gates.For(249).QuestId);
        Assert.Equal(69140u, Gates.For(248).QuestId);
    }

    [Fact]
    public void Overlapping_ranges_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new ProgressionGates(
        [
            new QuestGate(80, 141, 1, "a"),
            new QuestGate(141, 150, 2, "b"),
        ]));
    }
}

public class VistaOverridesTests
{
    [Fact]
    public void Parses_positions_and_comments()
    {
        const string json = """
            {
              "vistas": {
                "22": { "position": [211.5, 113.25, -216.75], "comment": "door" },
                "35": { "comment": "Jump puzzle" }
              }
            }
            """;

        var overrides = VistaOverrides.Parse(json);

        Assert.Equal(new Vector3(211.5f, 113.25f, -216.75f), overrides[22].Position);
        Assert.Equal("door", overrides[22].Comment);
        Assert.Null(overrides[35].Position);
        Assert.Equal("Jump puzzle", overrides[35].Comment);
    }

    [Fact]
    public void Parses_jump_puzzles()
    {
        const string json = """
            {
              "vistas": {
                "168": { "jumpPuzzle": { "start": [-41.66, 14.02, -34.77], "guide": "https://example.org/v" } },
                "35": { "jumpPuzzle": {} }
              }
            }
            """;

        var overrides = VistaOverrides.Parse(json);

        Assert.Equal(new Vector3(-41.66f, 14.02f, -34.77f), overrides[168].JumpPuzzle!.Start);
        Assert.Equal("https://example.org/v", overrides[168].JumpPuzzle!.Guide);
        Assert.NotNull(overrides[35].JumpPuzzle);
        Assert.Null(overrides[35].JumpPuzzle!.Start);
        Assert.Null(overrides[35].Position);
    }

    [Fact]
    public void Duplicate_vista_numbers_are_rejected()
    {
        const string json = """{ "vistas": { "22": { "comment": "a" }, "22": { "comment": "b" } } }""";
        Assert.ThrowsAny<JsonException>(() => VistaOverrides.Parse(json));
    }

    [Theory]
    [InlineData("""{ "vistas": { "0": { "comment": "a" } } }""")]
    [InlineData("""{ "vistas": { "abc": { "comment": "a" } } }""")]
    [InlineData("""{ "vistas": { "22": { "position": [1, 2] } } }""")]
    public void Invalid_entries_are_rejected(string json)
    {
        Assert.ThrowsAny<Exception>(() => VistaOverrides.Parse(json));
    }
}

public class DurationFormatTests
{
    [Theory]
    [InlineData(0, 0, 5, "00:05")]
    [InlineData(0, 12, 34, "12:34")]
    [InlineData(1, 2, 3, "01:02:03")]
    [InlineData(27, 0, 0, "27:00:00")]
    public void Compact(int h, int m, int s, string expected)
    {
        Assert.Equal(expected, DurationFormat.Compact(new TimeSpan(h, m, s)));
    }

    [Fact]
    public void Negative_is_zero()
    {
        Assert.Equal("00:00", DurationFormat.Compact(TimeSpan.FromSeconds(-3)));
    }
}
