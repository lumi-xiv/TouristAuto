using System;
using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class RouteFileTests
{
    private static readonly Route Sample = new("vista-035", 180,
    [
        new RoutePoint(new Vector3(97.18f, 55.49f, -471.64f), false),
        new RoutePoint(new Vector3(96.99f, 60.47f, -475.50f), true, Standing: true),
        new RoutePoint(new Vector3(96.41f, 60.69f, -477.04f), true, Sprint: true),
        new RoutePoint(new Vector3(96.49f, 70.11f, -485.98f), false),
    ])
    {
        Recorded = new DateTimeOffset(2026, 12, 20, 16, 28, 52, TimeSpan.Zero),
        FailedTriesErased = 7,
    };

    [Fact]
    public void A_route_survives_a_save_and_a_load()
    {
        var loaded = RouteFile.Parse(RouteFile.Serialize(Sample));
        Assert.Equal("vista-035", loaded.Name);
        Assert.Equal(180u, loaded.Territory);
        Assert.Equal(Sample.Recorded, loaded.Recorded);
        Assert.Equal(7, loaded.FailedTriesErased);
        Assert.Equal(Sample.Points, loaded.Points);
    }

    [Fact]
    public void A_point_is_written_like_in_vistas_jsonc()
    {
        var json = RouteFile.Serialize(Sample);
        Assert.Contains("{ \"at\": [96.99, 60.47, -475.50], \"jump\": true, \"standing\": true }", json);
        Assert.Contains("{ \"at\": [96.41, 60.69, -477.04], \"jump\": true, \"sprint\": true }", json);
        Assert.Contains("{ \"at\": [97.18, 55.49, -471.64] }", json);
    }

    [Fact]
    public void A_route_without_date_is_saved_without_date()
    {
        var json = RouteFile.Serialize(Sample with { Recorded = null });
        Assert.DoesNotContain("recorded", json);
        Assert.Null(RouteFile.Parse(json).Recorded);
    }

    [Fact]
    public void A_point_without_at_is_refused_by_name()
    {
        var e = Assert.Throws<RouteFileException>(() => RouteFile.Parse(
            """{ "name": "a", "territory": 1, "route": [ { "at": [1, 2, 3] }, { "jump": true } ] }"""));
        Assert.Contains("route[1]", e.Message);
        Assert.Contains("at", e.Message);
    }

    [Fact]
    public void A_point_with_two_coordinates_is_refused()
    {
        var e = Assert.Throws<RouteFileException>(() => RouteFile.Parse(
            """{ "name": "a", "territory": 1, "route": [ { "at": [1, 2] } ] }"""));
        Assert.Contains("route[0]", e.Message);
        Assert.Contains("3 coordinates", e.Message);
    }

    [Fact]
    public void An_empty_route_is_refused()
    {
        var e = Assert.Throws<RouteFileException>(() => RouteFile.Parse("""{ "name": "a", "territory": 1, "route": [] }"""));
        Assert.Contains("empty", e.Message);
    }

    [Theory]
    [InlineData("""{ "territory": 1, "route": [ { "at": [1, 2, 3] } ] }""", "name")]
    [InlineData("""{ "name": "a", "route": [ { "at": [1, 2, 3] } ] }""", "territory")]
    public void A_missing_name_or_territory_is_refused(string json, string field)
    {
        var e = Assert.Throws<RouteFileException>(() => RouteFile.Parse(json));
        Assert.Contains(field, e.Message);
    }

    [Fact]
    public void Broken_json_and_unknown_fields_are_refused()
    {
        Assert.Throws<RouteFileException>(() => RouteFile.Parse("{ oops"));
        Assert.Throws<RouteFileException>(() => RouteFile.Parse(
            """{ "name": "a", "territory": 1, "colour": "red", "route": [ { "at": [1, 2, 3] } ] }"""));
    }

    [Fact]
    public void The_export_is_the_route_array_of_vistas_jsonc()
    {
        var export = RouteFile.ToVistasJsonc(Sample.Points);
        var lines = export.Split('\n');
        Assert.Equal("\"route\": [", lines[0]);
        Assert.Equal("                { \"at\": [97.18, 55.49, -471.64] },", lines[1]);
        Assert.Equal("                { \"at\": [96.49, 70.11, -485.98] }", lines[4]);
        Assert.Equal("            ]", lines[5]);
        Assert.Equal(6, lines.Length);
    }

    [Fact]
    public void Author_check_and_edit_date_survive_a_save_and_a_load()
    {
        var signed = Sample with
        {
            Author = "Lumi",
            Checked = new RouteCheck("Lumi", new DateOnly(2026, 12, 21)),
            Edited = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero),
        };

        var json = RouteFile.Serialize(signed);
        var loaded = RouteFile.Parse(json);

        Assert.Contains("\"author\": \"Lumi\"", json);
        Assert.Contains("\"checked\": { \"by\": \"Lumi\", \"date\": \"2026-12-21\" }", json);
        Assert.Equal("Lumi", loaded.Author);
        Assert.Equal(signed.Checked, loaded.Checked);
        Assert.Equal(signed.Edited, loaded.Edited);
    }

    [Fact]
    public void A_check_without_date_or_checker_is_refused_by_name()
    {
        var noDate = RouteFile.Serialize(Sample).Replace("\"territory\": 180,", "\"territory\": 180, \"checked\": { \"by\": \"Lumi\" },");
        var noChecker = RouteFile.Serialize(Sample).Replace("\"territory\": 180,", "\"territory\": 180, \"checked\": { \"date\": \"2026-12-21\" },");

        Assert.Contains("checked", Assert.Throws<RouteFileException>(() => RouteFile.Parse(noDate)).Message);
        Assert.Contains("checked", Assert.Throws<RouteFileException>(() => RouteFile.Parse(noChecker)).Message);
    }

    [Fact]
    public void A_route_without_author_is_saved_without_author()
    {
        var json = RouteFile.Serialize(Sample);

        Assert.DoesNotContain("author", json);
        Assert.DoesNotContain("checked", json);
        Assert.DoesNotContain("edited", json);
        Assert.Null(RouteFile.Parse(json).Author);
    }

    [Fact]
    public void The_export_puts_author_and_check_before_the_route()
    {
        var export = RouteFile.ToVistasJsonc(Sample.Points, "Lumi", new RouteCheck("Lumi", new DateOnly(2026, 12, 21)));
        var lines = export.Split('\n');

        Assert.Equal("\"author\": \"Lumi\",", lines[0]);
        Assert.Equal("            \"checked\": { \"by\": \"Lumi\", \"date\": \"2026-12-21\" },", lines[1]);
        Assert.Equal("            \"route\": [", lines[2]);
        Assert.Equal("            ]", lines[^1]);
    }

    [Fact]
    public void An_exported_route_reads_back_in_vistas_jsonc_with_its_credit()
    {
        var export = RouteFile.ToVistasJsonc(Sample.Points, "Lumi", new RouteCheck("Lumi", new DateOnly(2026, 12, 21)));
        var json = "{ \"vistas\": { \"35\": { \"jumpPuzzle\": { " + export + " } } } }";

        var puzzle = TouristAuto.Domain.VistaOverrides.Parse(json)[35].JumpPuzzle!;

        Assert.Equal("Lumi", puzzle.Author);
        Assert.Equal(new RouteCheck("Lumi", new DateOnly(2026, 12, 21)), puzzle.Checked);
        Assert.Equal(Sample.Points, puzzle.Route);
    }
}
