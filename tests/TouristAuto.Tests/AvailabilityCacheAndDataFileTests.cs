using TouristAuto.Domain;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class AvailabilityCacheTests
{
    private static readonly DateTimeOffset DayStart = EorzeaClockTests.DayStart;

    [Fact]
    public void Cached_window_is_reused_until_it_ends_then_recomputed()
    {
        var conditions = new VistaConditions(800, 1159);
        var cache = new AvailabilityCache();

        var first = cache.Get(1, conditions, DayStart);
        Assert.Equal(first, cache.Get(1, conditions, DayStart.AddSeconds(175 * 9)));

        var afterEnd = cache.Get(1, conditions, first!.Value.End);
        Assert.Equal(first.Value.Start.AddSeconds(4200), afterEnd!.Value.Start);
    }

    [Fact]
    public void Unconditional_is_never_cached()
    {
        Assert.Null(new AvailabilityCache().Get(1, VistaConditions.None, DayStart));
    }
}

public class ShippedDataFileTests
{
    private static string DataFile([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "TouristAuto", "Data", "vistas.jsonc");

    [Fact]
    public void Shipped_overrides_match_touristmod_data()
    {
        var overrides = VistaOverrides.Parse(File.ReadAllText(DataFile()));

        // TouristMod (alydev, 18/08/2026): 33 corrected positions. Its comments were rewritten or removed on 28/12/2026.
        Assert.Equal(33, overrides.Values.Count(o => o.Position is not null));
        Assert.Equal(
            [9, 22, 36, 38, 50, 69, 140, 162, 168, 195, 205, 212, 265],
            overrides.Where(o => o.Value.Comment is not null).Select(o => o.Key).Order());
        Assert.DoesNotContain(overrides.Values, o => o.Comment is { } c && c.Contains("vnav"));

        // Multi-jump puzzles known on 20/12/2026: #35 (alydev), #165, #168, #263, #300; #195
        // after #168 (22/12/2026). #259 found on 26/12/2026: no way up on foot. The six others on 27/12/2026: no flight
        // lands on them and no path leads there.
        Assert.Equal(
            [9, 35, 50, 112, 124, 127, 142, 165, 168, 195, 205, 206, 259, 263, 300],
            overrides.Where(o => o.Value.JumpPuzzle is not null).Select(o => o.Key).Order());

        // The jump puzzles among them (27/12/2026): 4 jumps at least, or the end of another puzzle (#195).
        Assert.Equal(
            [35, 165, 168, 195, 259, 263, 300],
            overrides.Where(o => o.Value.JumpPuzzle is { } p && RouteNaming.IsJumpPuzzle(p.Route, p.After is not null)).Select(o => o.Key).Order());
    }

    // Routes recorded by Lumi on 20/12/2026 (#35 redone in the route editor on 21/12/2026: 6 jumps); vista points
    // from the game data (Level sheet). #168 taken point by point in game by Lumi on 22/12/2026 (Level 6970221).
    // #165 recorded and redone in the route editor by Lumi on 23/12/2026.
    // #263 recorded by Lumi on 23/12/2026 and redone in the route editor on 24/12/2026.
    // #300 recorded by Lumi on 25/12/2026 and redone in the route editor the same day.
    // #259 recorded by Lumi on 26/12/2026 and reworked in the route editor the same day.
    // #50, #112, #124, #127, #142 and #206 made by Lumi on 27/12/2026.
    // #195 recorded by Lumi on 22/12/2026 and redone in the route editor on 23/12/2026 (Level 7151103).
    [Theory]
    [InlineData(9, 2, 81.59f, 12.70f, -167.375f)]
    [InlineData(35, 6, 96.696f, 70.2372f, -486.023f)]
    [InlineData(50, 0, -300.78f, -32.57f, 293.48f)]
    [InlineData(112, 0, -622.92f, 158.73f, 672.81f)]
    [InlineData(124, 1, 369.83f, 205.73f, 62.09f)]
    [InlineData(127, 0, 45.365f, -133.864f, 843.267f)]
    [InlineData(142, 0, 168.109f, 8.496f, 304.277f)]
    [InlineData(165, 21, -91.7026f, 56.814f, -196.417f)]
    [InlineData(168, 51, -47.9968f, 109.016f, -59.1397f)]
    [InlineData(195, 2, -4.37274f, 5.2779f, -64.0847f)]
    [InlineData(205, 1, -129.26f, 15.03f, -0.01f)]
    [InlineData(206, 3, -38.18f, 1.46f, 94.75f)]
    [InlineData(259, 6, -174.585f, 43.4861f, 146.424f)]
    [InlineData(263, 36, -128.136f, 49.7376f, 96.3277f)]
    [InlineData(300, 73, 253.43f, 144.79f, -389.17f)]
    public void Recorded_route_ends_at_the_vista_point(int vista, int jumps, float x, float y, float z)
    {
        var route = VistaOverrides.Parse(File.ReadAllText(DataFile()))[vista].JumpPuzzle?.Route;

        Assert.NotNull(route);
        Assert.Equal(jumps, route.Count(p => p.Jump));
        Assert.False(route[^1].Jump);
        // The replay plays the emote at the last point: it must pass the same check as any emote.
        Assert.Null(SpotCheck.EmoteProblem(new System.Numerics.Vector3(x, y, z), route[^1].At));
    }
}
