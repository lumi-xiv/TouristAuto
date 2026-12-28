using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class TourPlannerTests
{
    private const uint Here = 1;
    private const uint Elsewhere = 2;

    /// <summary>Midnight in Eorzea. One Eorzea hour lasts 175 s; a trip 45 s in the zone, 75 s to another.</summary>
    private static readonly DateTimeOffset Midnight = DateTimeOffset.FromUnixTimeSeconds(4200L * 400_000);

    private readonly TourPlanner _planner = new(new TripEstimate(new TripTimes(), () => { }));

    private static DateTimeOffset Hour(double hour) => Midnight.AddSeconds(175 * hour);

    private static TourVista Free(int index, uint zone = Here) => new(index, zone, VistaConditions.None);

    private static TourVista Timed(int index, int from, int to, uint zone = Here) =>
        new(index, zone, new VistaConditions((ushort)(from * 100), (ushort)((to * 100) + 59)));

    /// <summary>Weather 1 happens 5% of the time: far rarer than a vista with only a time.</summary>
    private static TourVista Rare(int index, int from, int to, uint zone = Here) =>
        new(index, zone, new VistaConditions((ushort)(from * 100), (ushort)((to * 100) + 59), [1], new WeatherRateTable([1, 2], [5, 95])));

    /// <summary>The first midnight whose weather suits <see cref="Rare"/> from 0:00 to 7:59.</summary>
    private static DateTimeOffset RareMidnight()
    {
        var vista = Rare(0, 0, 7);
        var day = Midnight;
        while (!vista.Conditions.IsAvailableAt(day))
        {
            day = day.AddSeconds(4200);
        }

        return day;
    }

    private int? Pick(DateTimeOffset now, params TourVista[] vistas) => Now(_planner.Next(vistas, now, Here, null), now);

    private static int? Now(TourStep? step, DateTimeOffset now) => step is not null && step.LeaveAt <= now ? step.Vista.Index : null;

    [Fact]
    public void Nothing_left_gives_nothing() => Assert.Null(_planner.Next([], Midnight, Here, null));

    [Fact]
    public void Current_zone_first_then_the_lowest_number()
    {
        Assert.Equal(7, Pick(Midnight, Free(3, Elsewhere), Free(9), Free(7)));
        Assert.Equal(3, Pick(Midnight, Free(5, Elsewhere), Free(3, Elsewhere)));
    }

    [Fact]
    public void The_priority_comes_before_the_zone()
    {
        Assert.Equal(9, Pick(Midnight, Free(3) with { Priority = 1 }, Free(9, Elsewhere)));
        Assert.Equal(7, Pick(Midnight, Free(3, Elsewhere) with { Priority = 1 }, Free(7) with { Priority = 1 }, Free(1) with { Priority = 2 }));
    }

    [Fact]
    public void A_failed_vista_waits_for_every_priority() =>
        Assert.Equal(9, Pick(Midnight, Free(3) with { Rank = 1 }, Free(9, Elsewhere) with { Priority = 2 }));

    [Fact]
    public void An_open_window_comes_before_the_vistas_that_can_wait() =>
        Assert.Equal(9, Pick(Hour(10), Free(1), Timed(9, 10, 14, Elsewhere)));

    [Fact]
    public void The_rarest_open_window_comes_first()
    {
        var now = RareMidnight().AddSeconds(175);

        Assert.Equal(9, Pick(now, Timed(1, 0, 5), Rare(9, 0, 7, Elsewhere)));
    }

    [Theory]
    [InlineData(45 + 29, false)]
    [InlineData(45 + 31, true)]
    public void Needs_thirty_seconds_before_the_window_closes(int secondsLeft, bool goes)
    {
        var now = Hour(15).AddSeconds(-secondsLeft); // 10:00 to 14:59

        Assert.Equal(goes ? 1 : null, Pick(now, Timed(1, 10, 14)));
    }

    [Fact]
    public void Leaves_to_arrive_a_minute_before_the_window_opens()
    {
        var step = _planner.Next([Timed(1, 10, 14, Elsewhere)], Hour(5), Here, null)!;

        Assert.Equal(Hour(10).AddSeconds(-60 - 75), step.LeaveAt);
        Assert.Equal(Hour(10).AddSeconds(-60), step.ArriveAt);
        Assert.Equal(Hour(10), step.Window!.Value.Start);
    }

    [Fact]
    public void The_jump_puzzle_counts_in_the_trip()
    {
        var vista = Timed(1, 10, 14) with { PuzzleTime = TimeSpan.FromSeconds(100) };

        Assert.Equal(Hour(10).AddSeconds(-60 - 145), _planner.Next([vista], Hour(5), Here, null)!.LeaveAt);
    }

    [Fact]
    public void When_all_are_closed_the_first_one_to_leave_for_is_next()
    {
        var step = _planner.Next([Timed(1, 18, 20), Timed(2, 10, 14)], Hour(5), Here, null)!;

        Assert.Equal(2, step.Vista.Index);
        Assert.True(step.LeaveAt > Hour(5));
    }

    [Fact]
    public void A_window_that_closes_too_soon_gives_the_next_one()
    {
        var step = _planner.Next([Timed(1, 10, 14)], Hour(15).AddSeconds(-20), Here, null)!;

        Assert.Equal(Hour(34), step.Window!.Value.Start);
    }

    [Fact]
    public void A_common_trip_does_not_make_a_rare_window_be_missed()
    {
        // Open from 0:00 to 0:59 (175 s). The common one takes 225 s, then 45 s to come back: after the last moment to get there.
        var rare = Rare(9, 0, 0);
        var opens = RareMidnight();
        var now = opens.AddSeconds(-60 - 45 - 10); // 10 s before leaving for the rare one

        var step = _planner.Next([Free(1, Elsewhere) with { PuzzleTime = TimeSpan.FromSeconds(150) }, rare], now, Here, null)!;

        Assert.Equal(9, step.Vista.Index);
        Assert.Equal(now.AddSeconds(10), step.LeaveAt);
    }

    [Fact]
    public void A_common_window_about_to_close_does_not_delay_a_rare_one() =>
        Assert.Equal(9, Pick(RareMidnight().AddSeconds(10), Timed(1, 0, 0), Rare(9, 0, 7, Elsewhere)));

    [Fact]
    public void A_common_trip_that_leaves_enough_time_is_done_meanwhile()
    {
        var now = RareMidnight().AddSeconds(-600);

        Assert.Equal(1, Pick(now, Free(1, Elsewhere), Rare(9, 0, 0)));
    }

    [Fact]
    public void A_puzzle_that_starts_from_another_waits_for_it_then_comes_right_after()
    {
        var first = Free(167, Elsewhere);
        var second = Free(194) with { After = 167 };

        Assert.Equal(167, Pick(Midnight, first, second));
        Assert.Equal(194, _planner.Next([second, Free(1)], Midnight, Here, justDone: 167)!.Vista.Index);
    }

    [Fact]
    public void A_puzzle_whose_first_part_is_not_to_do_is_done_alone() =>
        Assert.Equal(194, Pick(Midnight, Free(194) with { After = 167 }));

    [Fact]
    public void Failed_ones_come_last() =>
        Assert.Equal(8, Pick(Midnight, Free(1) with { Rank = 1 }, Free(8, Elsewhere)));

    [Fact]
    public void A_vista_that_never_opens_is_told_and_does_not_block()
    {
        var never = new TourVista(1, Here, new VistaConditions(0, 0, [5], new WeatherRateTable([1], [100])));

        Assert.True(_planner.NeverOpens(never, Midnight));
        Assert.False(_planner.NeverOpens(Timed(2, 10, 14), Midnight));
        Assert.False(_planner.NeverOpens(Free(3), Midnight));
        Assert.Null(_planner.Next([never], Midnight, Here, null));
        Assert.Equal(3, Pick(Midnight, never, Free(3)));
    }

    [Fact]
    public void A_whole_tour_misses_nothing_and_never_does_a_closed_vista()
    {
        var left = new List<TourVista> { Free(1), Free(2, Elsewhere), Timed(3, 10, 14), Timed(4, 17, 17, Elsewhere), Timed(5, 17, 17), Rare(6, 0, 7) };
        var now = Hour(3);
        var zone = Here;
        while (left.Count > 0)
        {
            var step = _planner.Next(left, now, zone, null)!;
            now = step.LeaveAt > now ? step.LeaveAt : now;
            now += step.ArriveAt - step.LeaveAt;
            now = step.Window is { } window && window.Start > now ? window.Start : now;
            Assert.True(step.Vista.Conditions.IsAvailableAt(now), $"#{step.Vista.Index} closed at arrival");
            zone = step.Vista.Zone;
            left.Remove(step.Vista);
        }

        Assert.True(now - Hour(3) < TimeSpan.FromDays(3));
    }
}
