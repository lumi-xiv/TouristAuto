using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class VistaConditionsTests
{
    private static readonly DateTimeOffset DayStart = EorzeaClockTests.DayStart;

    private static DateTimeOffset At(int hour, int minute = 0) =>
        DayStart.AddMilliseconds(((hour * 60) + minute) * 175_000L / 60);

    [Theory]
    [InlineData(8, 0, true)]
    [InlineData(11, 59, true)]
    [InlineData(12, 0, false)]
    [InlineData(7, 59, false)]
    public void Time_window_within_a_day(int hour, int minute, bool expected)
    {
        var conditions = new VistaConditions(800, 1159);
        Assert.Equal(expected, conditions.IsTimeOk(new TimeSpan(hour, minute, 0)));
    }

    [Theory]
    [InlineData(23, 0, true)]
    [InlineData(3, 0, true)]
    [InlineData(4, 59, true)]
    [InlineData(5, 0, false)]
    [InlineData(17, 59, false)]
    [InlineData(18, 0, true)]
    public void Time_window_across_midnight(int hour, int minute, bool expected)
    {
        // #190 The Yawn: 18:00 to 04:59.
        var conditions = new VistaConditions(1800, 459);
        Assert.Equal(expected, conditions.IsTimeOk(new TimeSpan(hour, minute, 0)));
    }

    [Fact]
    public void Unconditional_vista_has_no_window()
    {
        Assert.True(VistaConditions.None.IsAvailableAt(DayStart));
        Assert.Null(VistaConditions.None.FindWindow(DayStart));
    }

    [Fact]
    public void Window_before_opening()
    {
        var window = new VistaConditions(800, 1159).FindWindow(At(6));
        Assert.Equal(new AvailabilityWindow(At(8), At(12)), window);
    }

    [Fact]
    public void Window_while_open_starts_now()
    {
        var now = At(9, 30);
        var window = new VistaConditions(800, 1159).FindWindow(now);
        Assert.Equal(new AvailabilityWindow(now, At(12)), window);
    }

    [Fact]
    public void Window_after_closing_is_next_day()
    {
        var window = new VistaConditions(800, 1159).FindWindow(At(13));
        Assert.Equal(new AvailabilityWindow(At(8).AddSeconds(4200), At(12).AddSeconds(4200)), window);
    }

    [Fact]
    public void Window_across_midnight()
    {
        var window = new VistaConditions(1800, 459).FindWindow(At(12));
        Assert.Equal(new AvailabilityWindow(At(18), At(5).AddSeconds(4200)), window);
    }

    [Fact]
    public void Weather_that_always_happens_behaves_like_time_only()
    {
        var rates = new WeatherRateTable([7], [100]);
        var conditions = new VistaConditions(800, 1159, [7], rates);
        Assert.Equal(new AvailabilityWindow(At(8), At(12)), conditions.FindWindow(At(6)));
    }

    [Fact]
    public void Weather_that_never_happens_gives_no_window()
    {
        var rates = new WeatherRateTable([7], [100]);
        var conditions = new VistaConditions(800, 1159, [8], rates);
        Assert.Null(conditions.FindWindow(At(6), maxEorzeaHours: 500));
    }

    [Fact]
    public void Weather_requirement_without_rates_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new VistaConditions(800, 1159, [7], null));
    }

    [Fact]
    public void Found_windows_are_exact_and_first()
    {
        var rates = new WeatherRateTable([1, 2], [50, 50]);
        var conditions = new VistaConditions(800, 1159, [1], rates);
        var now = At(3);

        for (var i = 0; i < 50; i++, now = now.AddSeconds(1234))
        {
            var window = conditions.FindWindow(now);
            Assert.NotNull(window);
            var (start, end) = window.Value;

            Assert.True(conditions.IsAvailableAt(start));
            Assert.True(conditions.IsAvailableAt(end.AddSeconds(-1)));
            Assert.False(conditions.IsAvailableAt(end));
            Assert.True(start >= now);

            // No earlier opening between now and start (sampled every Eorzea hour).
            for (var t = EorzeaClock.FloorToEorzeaHour(now).AddSeconds(175); t < start; t = t.AddSeconds(175))
            {
                Assert.False(conditions.IsAvailableAt(t));
            }
        }
    }
}
