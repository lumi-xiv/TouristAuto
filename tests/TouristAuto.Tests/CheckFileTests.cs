using System.Text.Json;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class CheckFileTests
{
    private static string One(string entry) => $"{{ \"checks\": {{ {entry} }} }}";

    [Fact]
    public void Reads_a_proof()
    {
        var checks = CheckFile.Parse(One("""
            // A comment.
            "210": { "by": "game", "at": "2026-12-26", "margin": 1.04, "way": "1.00,2.00,3.00" },
            "47": { "by": "zone", "at": "2026-12-25", "way": "route ABC" }
            """));

        Assert.Equal([47, 210], checks.Keys.Order());
        Assert.Equal((ProvenBy.Game, 1.04f, "1.00,2.00,3.00"), (checks[210].By, checks[210].Margin, checks[210].Way));
        Assert.Equal((ProvenBy.Zone, null, "route ABC"), (checks[47].By, checks[47].Margin, checks[47].Way));
        Assert.Equal(new DateOnly(2026, 12, 26), DateOnly.FromDateTime(checks[210].ProvenAt!.Value.UtcDateTime));
        Assert.Null(checks[210].Problem);
    }

    [Theory]
    [InlineData("""{ "by": "game", "at": "2026-12-26", "way": "a" }""", "0", "Invalid vista number '0'")]
    [InlineData("""{ "by": "game", "at": "2026-12-26", "way": "a" }""", "341", "Invalid vista number '341'")]
    [InlineData("""{ "by": "me", "at": "2026-12-26", "way": "a" }""", "38", "Vista 38: \"by\"")]
    [InlineData("""{ "by": "nothing", "at": "2026-12-26", "way": "a" }""", "38", "Vista 38: \"by\"")]
    [InlineData("""{ "at": "2026-12-26", "way": "a" }""", "38", "Vista 38: \"by\"")]
    [InlineData("""{ "by": "game", "at": "26/12/2026", "way": "a" }""", "38", "Vista 38: \"at\"")]
    [InlineData("""{ "by": "game", "way": "a" }""", "38", "Vista 38: \"at\"")]
    [InlineData("""{ "by": "game", "at": "2026-12-26" }""", "38", "Vista 38: \"way\"")]
    [InlineData("""{ "by": "zone", "at": "2026-12-26", "margin": -0.1, "way": "a" }""", "38", "Vista 38: \"margin\"")]
    public void A_wrong_entry_is_refused_by_name(string entry, string number, string message) =>
        Assert.Contains(message, Assert.Throws<JsonException>(() => CheckFile.Parse(One($"\"{number}\": {entry}"))).Message);

    [Fact]
    public void Duplicates_and_unknown_fields_are_refused()
    {
        const string Entry = """{ "by": "game", "at": "2026-12-26", "way": "a" }""";
        Assert.Throws<JsonException>(() => CheckFile.Parse(One($"\"38\": {Entry}, \"38\": {Entry}")));
        Assert.Throws<JsonException>(() => CheckFile.Parse(One("""38": { "by": "game", "at": "2026-12-26", "way": "a", "who": "me" }""".Insert(0, "\""))));
    }

    [Fact]
    public void What_is_written_reads_the_same_and_problems_are_left_out()
    {
        var at = new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.Zero);
        var text = CheckFile.Write(
        [
            (210, "1.00,2.00,3.00", new CheckStatus(CheckState.Verified, at, 1.044f, "stuck", at)),
            (47, "route ABC", new CheckStatus(CheckState.Checked, at, null, null, null)),
            (38, "4.00,2.00,3.00", new CheckStatus(CheckState.ToFix, null, null, "stuck", at)),
            (39, "5.00,2.00,3.00", new CheckStatus(CheckState.Unknown, null, null, null, null)),
        ]);

        var checks = CheckFile.Parse(text);

        Assert.True(text.IndexOf("\"47\"", StringComparison.Ordinal) < text.IndexOf("\"210\"", StringComparison.Ordinal));
        Assert.DoesNotContain("stuck", text, StringComparison.Ordinal);
        Assert.Equal([47, 210], checks.Keys.Order());
        Assert.Equal((ProvenBy.Game, 1.04f, "1.00,2.00,3.00"), (checks[210].By, checks[210].Margin, checks[210].Way));
        Assert.Equal((ProvenBy.Zone, null, "route ABC"), (checks[47].By, checks[47].Margin, checks[47].Way));
    }

    [Fact]
    public void Nothing_proven_writes_an_empty_list() => Assert.Empty(CheckFile.Parse(CheckFile.Write([])));
}

public class ShippedChecksTests
{
    private static string DataFile(string name, [System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "TouristAuto", "Data", name);

    [Fact]
    public void The_shipped_list_reads_and_its_routes_are_the_shipped_ones()
    {
        var checks = CheckFile.Parse(File.ReadAllText(DataFile("checks.jsonc")));
        var overrides = VistaOverrides.Parse(File.ReadAllText(DataFile("vistas.jsonc")));

        // 27/12/2026: every vista is proven, 42 logged by the game during a trip of the plugin, the others replayed in the zone.
        Assert.Equal(Enumerable.Range(1, VistaOverrides.MaxVistaNumber), checks.Keys.Order());
        Assert.Equal(42, checks.Values.Count(c => c.By == ProvenBy.Game));
        Assert.All(checks, check =>
        {
            var route = overrides.GetValueOrDefault(check.Key)?.JumpPuzzle?.Route;
            Assert.Equal(route is not null, check.Value.Way.StartsWith("route ", StringComparison.Ordinal));
            if (route is not null)
            {
                Assert.Equal(VistaChecks.WayOf(default, route), check.Value.Way);
            }
        });
    }
}
