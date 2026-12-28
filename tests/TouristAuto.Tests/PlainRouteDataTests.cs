using System.Text.Json;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>A route with too few jumps for a puzzle is written under "route" in Data/vistas.jsonc, not under "jumpPuzzle".</summary>
public class PlainRouteDataTests
{
    private const string Walk = """{ "author": "Lumi", "route": [ { "at": [1, 2, 3] }, { "at": [4, 5, 6] } ] }""";
    private const string Jump = """{ "route": [ { "at": [1, 2, 3], "jump": true }, { "at": [4, 5, 6] } ] }""";

    private const string Puzzle =
        """{ "route": [ { "at": [1, 2, 3], "jump": true }, { "at": [2, 2, 3], "jump": true }, { "at": [3, 2, 3], "jump": true }, { "at": [4, 2, 3], "jump": true }, { "at": [5, 5, 6] } ] }""";

    private static string File(string entry) => $$"""{ "vistas": { "112": { {{entry}} } } }""";

    [Fact]
    public void A_plain_route_is_read_like_the_route_of_a_puzzle()
    {
        var read = VistaOverrides.Parse(File($"\"route\": {Walk}"))[112].JumpPuzzle;

        Assert.Equal("Lumi", read?.Author);
        Assert.Equal(2, read?.Route?.Count);
    }

    [Fact]
    public void A_plain_route_may_hold_a_jump() =>
        Assert.Equal(2, VistaOverrides.Parse(File($"\"route\": {Jump}"))[112].JumpPuzzle?.Route?.Count);

    [Fact]
    public void A_jump_puzzle_written_as_a_plain_route_is_refused() =>
        Assert.Throws<JsonException>(() => VistaOverrides.Parse(File($"\"route\": {Puzzle}")));

    [Fact]
    public void A_plain_route_without_points_is_refused() =>
        Assert.Throws<JsonException>(() => VistaOverrides.Parse(File("\"route\": { \"author\": \"Lumi\" }")));

    [Fact]
    public void Both_names_for_one_vista_are_refused() =>
        Assert.Throws<JsonException>(() => VistaOverrides.Parse(File($"\"route\": {Walk}, \"jumpPuzzle\": {Jump}")));
}
