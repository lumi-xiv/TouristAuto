using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class TourTests
{
    [Fact]
    public void Simulated_vista_is_not_complete()
    {
        var simulation = new SimulationSet(new List<int> { 8 }, () => { });

        Assert.False(simulation.EffectiveComplete(8, loggedByGame: true));
        Assert.True(simulation.EffectiveComplete(9, loggedByGame: true));
        Assert.False(simulation.EffectiveComplete(9, loggedByGame: false));
    }

    [Fact]
    public void Toggle_adds_then_removes_and_notifies()
    {
        var changes = 0;
        var simulation = new SimulationSet(new List<int>(), () => changes++);

        simulation.Toggle(8);
        Assert.Equal(1, simulation.Count);
        simulation.Toggle(8);
        Assert.Equal(0, simulation.Count);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Queue_walks_indices_in_order()
    {
        var queue = new TourQueue([5, 2, 9], "test");

        Assert.Equal(5, queue.MoveNext());
        Assert.Equal(2, queue.MoveNext());
        Assert.Equal(9, queue.MoveNext());
        Assert.Null(queue.MoveNext());
        Assert.True(queue.IsFinished);
        Assert.Equal(3, queue.Total);
    }

    [Fact]
    public void Queue_keeps_results()
    {
        var queue = new TourQueue([5, 2], "test");
        queue.MoveNext();
        queue.Record(new TourResult(6, "A", TourOutcome.Logged, "Verifying", TimeSpan.Zero, null));
        queue.MoveNext();
        queue.Record(new TourResult(3, "B", TourOutcome.Skipped, "Start", TimeSpan.Zero, "locked"));

        Assert.Equal(2, queue.Results.Count);
        Assert.Equal(2, queue.Done);
    }

    [Theory]
    [InlineData(TourOutcome.Interrupted)]
    [InlineData(TourOutcome.Stopped)]
    public void Interrupted_and_stopped_end_the_tour(TourOutcome outcome) =>
        Assert.False(TourPolicy.ShouldContinue(outcome));

    [Theory]
    [InlineData(TourOutcome.Logged)]
    [InlineData(TourOutcome.SimulatedOk)]
    [InlineData(TourOutcome.PuzzleStart)]
    [InlineData(TourOutcome.Skipped)]
    [InlineData(TourOutcome.Failed)]
    public void Skipped_and_failed_continue_the_tour(TourOutcome outcome) =>
        Assert.True(TourPolicy.ShouldContinue(outcome));
}

public class TourPreCheckTests
{
    [Fact]
    public void Logged_and_not_simulated_is_skipped() =>
        Assert.Equal("already logged", TourPolicy.PreCheck(loggedByGame: true, simulated: false, unlockedInGame: true, availableNow: true));

    [Fact]
    public void Locked_is_skipped() =>
        Assert.Equal("locked", TourPolicy.PreCheck(loggedByGame: false, simulated: false, unlockedInGame: false, availableNow: true));

    [Fact]
    public void Closed_vista_is_skipped_before_travelling() =>
        Assert.Equal("not available now (time/weather)", TourPolicy.PreCheck(loggedByGame: false, simulated: false, unlockedInGame: true, availableNow: false));

    [Fact]
    public void Replay_ignores_time_and_weather() =>
        Assert.Null(TourPolicy.PreCheck(loggedByGame: true, simulated: true, unlockedInGame: true, availableNow: false));

    [Fact]
    public void Simulated_but_never_logged_is_a_real_attempt() =>
        Assert.Equal("not available now (time/weather)", TourPolicy.PreCheck(loggedByGame: false, simulated: true, unlockedInGame: true, availableNow: false));

    [Fact]
    public void Open_and_not_done_goes() =>
        Assert.Null(TourPolicy.PreCheck(loggedByGame: false, simulated: false, unlockedInGame: true, availableNow: true));

    [Fact]
    public void A_puzzle_run_replays_logged_vistas()
    {
        Assert.Null(TourPolicy.PreCheck(loggedByGame: true, simulated: false, unlockedInGame: true, availableNow: false, replayLogged: true));
        Assert.Equal("not available now (time/weather)", TourPolicy.PreCheck(loggedByGame: false, simulated: false, unlockedInGame: true, availableNow: false, replayLogged: true));
        Assert.Equal("locked", TourPolicy.PreCheck(loggedByGame: false, simulated: false, unlockedInGame: false, availableNow: true, replayLogged: true));
    }

    [Fact]
    public void Travel_budget_grows_with_distance()
    {
        Assert.Equal(TimeSpan.FromSeconds(90), TourPolicy.TravelBudget(0));
        Assert.Equal(TimeSpan.FromSeconds(90 + 500), TourPolicy.TravelBudget(1000));
    }
}
