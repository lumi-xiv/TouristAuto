using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class EorzeaClockTests
{
    // 420 000 000 s is a multiple of 4200 s: the start of an Eorzea day (00:00).
    internal static readonly DateTimeOffset DayStart = DateTimeOffset.FromUnixTimeSeconds(4200L * 100_000);

    [Fact]
    public void Day_start_is_midnight()
    {
        Assert.Equal(TimeSpan.Zero, EorzeaClock.TimeOfDay(DayStart));
    }

    [Fact]
    public void One_eorzea_hour_is_175_earth_seconds()
    {
        Assert.Equal(TimeSpan.FromHours(1), EorzeaClock.TimeOfDay(DayStart.AddSeconds(175)));
        Assert.Equal(TimeSpan.FromHours(13), EorzeaClock.TimeOfDay(DayStart.AddSeconds(175 * 13)));
    }

    [Fact]
    public void Half_an_eorzea_hour_is_87_5_earth_seconds()
    {
        Assert.Equal(TimeSpan.FromMinutes(30), EorzeaClock.TimeOfDay(DayStart.AddMilliseconds(87_500)));
    }

    [Fact]
    public void Eorzea_day_wraps_after_4200_earth_seconds()
    {
        Assert.Equal(TimeSpan.Zero, EorzeaClock.TimeOfDay(DayStart.AddSeconds(4200)));
    }

    [Fact]
    public void Floor_to_eorzea_hour()
    {
        Assert.Equal(DayStart.AddSeconds(175), EorzeaClock.FloorToEorzeaHour(DayStart.AddSeconds(200)));
        Assert.Equal(DayStart.AddSeconds(175), EorzeaClock.FloorToEorzeaHour(DayStart.AddSeconds(175)));
    }

    [Fact]
    public void Earth_time_of_eorzea_hour_on_same_day()
    {
        Assert.Equal(DayStart.AddSeconds(175 * 8), EorzeaClock.EarthTimeOfHour(DayStart.AddSeconds(10), 8));
    }
}
