using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class WeatherForecastTests
{
    /// <summary>
    /// Verbatim copy of CalculateTarget from FFXIVWeather.Lumina (karashiiro, MIT), itself from SaintCoinach.
    /// Used as the reference to prove the port gives identical results.
    /// </summary>
    private static int ReferenceTarget(DateTime time)
    {
        var unix = (int)(time - new DateTime(1970, 1, 1)).TotalSeconds;
        var bell = unix / 175;
        var increment = ((uint)(bell + 8 - (bell % 8))) % 24;
        var totalDays = (uint)(unix / 4200);
        var calcBase = (totalDays * 0x64) + increment;
        var step1 = (calcBase << 0xB) ^ calcBase;
        var step2 = (step1 >> 8) ^ step1;
        return (int)(step2 % 0x64);
    }

    [Fact]
    public void Target_matches_reference_implementation()
    {
        var random = new Random(1234);
        var from = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var to = new DateTimeOffset(2037, 12, 31, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        for (var i = 0; i < 20_000; i++)
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(random.NextInt64(from, to));
            Assert.Equal(ReferenceTarget(at.UtcDateTime), WeatherForecast.CalculateTarget(at));
        }
    }

    [Fact]
    public void Target_is_constant_within_a_weather_period()
    {
        var periodStart = DateTimeOffset.FromUnixTimeSeconds(1400L * 1_250_000);
        var expected = WeatherForecast.CalculateTarget(periodStart);
        for (var s = 0; s < 1400; s += 7)
        {
            Assert.Equal(expected, WeatherForecast.CalculateTarget(periodStart.AddSeconds(s)));
        }
    }

    [Theory]
    [InlineData(0, 1u)]
    [InlineData(19, 1u)]
    [InlineData(20, 2u)]
    [InlineData(49, 2u)]
    [InlineData(50, 3u)]
    [InlineData(99, 3u)]
    public void Select_weather_by_cumulative_rate(int target, uint expected)
    {
        var table = new WeatherRateTable([1, 2, 3], [20, 30, 50]);
        Assert.Equal(expected, WeatherForecast.SelectWeather(table, target));
    }

    [Fact]
    public void Select_weather_rejects_incomplete_table()
    {
        var table = new WeatherRateTable([1], [40]);
        Assert.Throws<InvalidOperationException>(() => WeatherForecast.SelectWeather(table, 60));
    }

    [Fact]
    public void Period_start_is_aligned_on_8_eorzea_hours()
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(1400L * 1_250_000 + 999);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1400L * 1_250_000), WeatherForecast.PeriodStart(at));
    }
}
