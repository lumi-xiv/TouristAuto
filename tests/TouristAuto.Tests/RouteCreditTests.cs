using System;
using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class RouteCreditTests
{
    // Noon UTC: the same day in every time zone from UTC-11 to UTC+11.
    private static readonly DateTimeOffset Dec20 = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Dec21 = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    private static readonly RouteCheck CheckedByLumi = new("Lumi", new DateOnly(2026, 12, 21));

    private static Route Route(string? author, RouteCheck? check = null, DateTimeOffset? recorded = null, DateTimeOffset? edited = null) =>
        new("vista-035", 180, [new RoutePoint(Vector3.Zero, false), new RoutePoint(Vector3.One, true)])
        {
            Author = author,
            Checked = check,
            Recorded = recorded,
            Edited = edited,
            FailedTriesErased = 7,
        };

    [Fact]
    public void The_line_names_the_author_and_the_check()
    {
        Assert.Equal("by Lumi, checked 21/12/2026", RouteCredit.Line(Route("Lumi", CheckedByLumi)));
    }

    [Fact]
    public void A_check_by_someone_else_names_the_checker()
    {
        Assert.Equal("by pot0to, checked 21/12/2026 by Lumi", RouteCredit.Line(Route("pot0to", CheckedByLumi)));
    }

    [Fact]
    public void A_route_never_checked_says_so()
    {
        Assert.Equal("by Lumi, not checked yet", RouteCredit.Line(Route("Lumi")));
        Assert.Equal("author unknown, not checked yet", RouteCredit.Line(Route(null)));
    }

    [Fact]
    public void A_route_replayed_to_the_end_is_checked()
    {
        var route = Route("Lumi");
        var signed = RouteCredit.AfterReplay(route, route.Points, "Lumi", Dec21);

        Assert.Equal("by Lumi, checked 21/12/2026", RouteCredit.Line(signed!));
        Assert.Same(route.Points, signed!.Points);
    }

    [Fact]
    public void A_replay_signs_nothing_without_a_name_on_a_checked_route_or_on_another_one()
    {
        var route = Route("Lumi");
        Assert.Null(RouteCredit.AfterReplay(null, route.Points, "Lumi", Dec21));
        Assert.Null(RouteCredit.AfterReplay(route, route.Points, null, Dec21));
        Assert.Null(RouteCredit.AfterReplay(Route("Lumi", CheckedByLumi), route.Points, "Lumi", Dec21));
        Assert.Null(RouteCredit.AfterReplay(route, [new(Vector3.Zero, false), new(Vector3.UnitX, true)], "Lumi", Dec21));
    }

    [Fact]
    public void The_history_gives_the_recording_and_edit_dates()
    {
        Assert.Equal("recorded 20/12/2026, edited 21/12/2026", RouteCredit.History(Route("Lumi", recorded: Dec20, edited: Dec21)));
        Assert.Equal("recorded 20/12/2026", RouteCredit.History(Route("Lumi", recorded: Dec20)));
        Assert.Null(RouteCredit.History(Route("Lumi")));
    }

    [Fact]
    public void An_edit_adds_the_editor_dates_it_and_drops_the_check()
    {
        var before = Route("pot0to", CheckedByLumi, recorded: Dec20);
        RoutePoint[] points = [new(Vector3.UnitX, false), new(Vector3.UnitY, false)];

        var after = RouteCredit.AfterEdit(before, "vista-035", 180, points, "Lumi", Dec21);

        Assert.Equal(points, after.Points);
        Assert.Equal("pot0to, Lumi", after.Author);
        Assert.Equal(Dec21, after.Edited);
        Assert.Null(after.Checked);
        Assert.Equal(Dec20, after.Recorded);
        Assert.Equal(7, after.FailedTriesErased);
    }

    [Fact]
    public void An_edit_of_a_new_route_is_signed_by_the_editor()
    {
        var after = RouteCredit.AfterEdit(null, "vista-168", 628, [new RoutePoint(Vector3.Zero, false)], "Lumi", Dec21);

        Assert.Equal("Lumi", after.Author);
        Assert.Null(after.Recorded);
    }

    [Fact]
    public void Marking_as_checked_keeps_the_route_and_dates_the_check()
    {
        var route = Route("Lumi", recorded: Dec20);

        var checkedRoute = RouteCredit.MarkChecked(route, "Lumi", Dec21);

        Assert.Equal(new RouteCheck("Lumi", new DateOnly(2026, 12, 21)), checkedRoute.Checked);
        Assert.Equal(route.Points, checkedRoute.Points);
        Assert.Equal("Lumi", checkedRoute.Author);
        Assert.Equal(Dec20, checkedRoute.Recorded);
    }

    [Theory]
    [InlineData(null, "Lumi", "Lumi")]
    [InlineData("Lumi", "Lumi", "Lumi")]
    [InlineData("pot0to (converted by Lumi, personal use)", "Lumi", "pot0to (converted by Lumi, personal use)")]
    [InlineData("pot0to", "Lumi", "pot0to, Lumi")]
    [InlineData("pot0to", "", "pot0to")]
    [InlineData("pot0to", null, "pot0to")]
    [InlineData(null, "  ", null)]
    public void An_editor_is_added_to_the_authors_once(string? previous, string? editor, string? expected)
    {
        Assert.Equal(expected, RouteCredit.WithAuthor(previous, editor));
    }
}
