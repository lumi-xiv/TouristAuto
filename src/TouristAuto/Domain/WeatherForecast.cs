using System;
using System.Collections.Generic;

namespace TouristAuto.Domain;

/// <summary>A zone's weather table (WeatherRate sheet): weather ids with their chance, summing to 100.</summary>
public sealed record WeatherRateTable(IReadOnlyList<uint> Weathers, IReadOnlyList<byte> Rates);

/// <summary>
/// Weather forecast. The target calculation is ported from FFXIVWeather.Lumina
/// (https://github.com/karashiiro/FFXIVWeather.Lumina, MIT, karashiiro), itself from SaintCoinach.
/// Changes: computed on 64-bit Unix seconds (the original casts to int, which overflows in 2038)
/// and the weather is looked up by id instead of by position in the Weather sheet.
/// </summary>
public static class WeatherForecast
{
    /// <summary>A weather period lasts 8 Eorzea hours = 1400 Earth seconds.</summary>
    public const long PeriodSeconds = 1400;

    public static int CalculateTarget(DateTimeOffset earth)
    {
        var unix = earth.ToUnixTimeSeconds();
        var bell = unix / 175;
        // For the calculation, 16:00 is 0, 00:00 is 8 and 08:00 is 16.
        var increment = (uint)((bell + 8 - (bell % 8)) % 24);
        var totalDays = (uint)(unix / 4200);

        var calcBase = (totalDays * 100) + increment;
        var step1 = (calcBase << 11) ^ calcBase;
        var step2 = (step1 >> 8) ^ step1;
        return (int)(step2 % 100);
    }

    public static uint SelectWeather(WeatherRateTable table, int target)
    {
        var accumulator = 0;
        for (var i = 0; i < table.Rates.Count && i < table.Weathers.Count; i++)
        {
            accumulator += table.Rates[i];
            if (target < accumulator)
            {
                return table.Weathers[i];
            }
        }

        throw new InvalidOperationException($"Weather rate table sums to {accumulator}, no weather for target {target}.");
    }

    public static uint WeatherAt(WeatherRateTable table, DateTimeOffset earth) =>
        SelectWeather(table, CalculateTarget(earth));

    public static DateTimeOffset PeriodStart(DateTimeOffset earth)
    {
        var unix = earth.ToUnixTimeSeconds();
        return DateTimeOffset.FromUnixTimeSeconds(unix - (unix % PeriodSeconds));
    }
}
