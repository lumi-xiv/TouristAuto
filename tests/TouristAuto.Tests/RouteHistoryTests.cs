using System.Collections.Generic;
using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class RouteHistoryTests
{
    private static List<RoutePoint> Route() =>
    [
        new(new Vector3(0, 0, 0), false),
        new(new Vector3(1, 0, 0), true),
        new(new Vector3(2, 1, 0), false),
    ];

    [Fact]
    public void Undo_gives_back_the_points_and_selection_before_the_last_change()
    {
        var history = new RouteHistory();
        var route = Route();
        history.Record(route, 2);
        RouteEdit.Delete(route, 2, out var selection);

        var before = history.Undo(route, selection);

        Assert.NotNull(before);
        Assert.Equal(Route(), before.Points);
        Assert.Equal(2, before.Selected);
    }

    [Fact]
    public void Undo_twice_goes_back_two_changes()
    {
        var history = new RouteHistory();
        var route = Route();
        history.Record(route, 1);
        RouteEdit.SetJump(route, 1, false);
        history.Record(route, 0);
        RouteEdit.MoveTo(route, 0, new Vector3(5, 5, 5));

        var first = history.Undo(route, 0)!;
        var second = history.Undo(first.Points, first.Selected)!;

        Assert.Equal(Route(), second.Points);
        Assert.Equal(1, second.Selected);
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void Redo_gives_back_the_change_undone()
    {
        var history = new RouteHistory();
        var route = Route();
        history.Record(route, 1);
        RouteEdit.SetJump(route, 1, false);
        var changed = new List<RoutePoint>(route);

        var undone = history.Undo(route, 1)!;
        var redone = history.Redo(undone.Points, undone.Selected);

        Assert.NotNull(redone);
        Assert.Equal(changed, redone.Points);
        Assert.Equal(1, redone.Selected);
        Assert.True(history.CanUndo);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void A_new_change_after_an_undo_clears_redo()
    {
        var history = new RouteHistory();
        var route = Route();
        history.Record(route, 1);
        RouteEdit.SetJump(route, 1, false);
        var undone = history.Undo(route, 1)!;

        history.Record(undone.Points, 0);

        Assert.False(history.CanRedo);
        Assert.Null(history.Redo(undone.Points, 0));
    }

    [Fact]
    public void Nothing_to_undo_or_redo_gives_null()
    {
        var history = new RouteHistory();

        Assert.False(history.CanUndo);
        Assert.Null(history.Undo(Route(), 0));
        Assert.Null(history.Redo(Route(), 0));
    }

    [Fact]
    public void A_recorded_state_is_a_copy_of_the_points()
    {
        var history = new RouteHistory();
        var route = Route();
        history.Record(route, 0);

        route.Clear();

        Assert.Equal(Route(), history.Undo(route, 0)!.Points);
    }

    [Fact]
    public void Clear_forgets_everything()
    {
        var history = new RouteHistory();
        var route = Route();
        history.Record(route, 0);
        history.Undo(route, 0);
        history.Record(route, 0);

        history.Clear();

        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
    }
}
