using System;
using System.Collections.Generic;
using System.Linq;

namespace TouristAuto.Domain;

/// <summary>A period during which a vista can be logged. <see cref="Start"/> is clamped to "now" when already open.</summary>
public readonly record struct AvailabilityWindow(DateTimeOffset Start, DateTimeOffset End)
{
    public bool Contains(DateTimeOffset at) => at >= Start && at < End;
}

/// <summary>
/// Time and weather requirements of a vista. Times come from the Adventure sheet as HHMM
/// (MinTime inclusive from HH:MM:00, MaxTime inclusive up to HH:MM:59); 0/0 means any time.
/// Every timed vista in the game data (82 of 340, checked 20/12/2026) starts on a full hour and
/// ends on HH:59, so availability only changes on Eorzea hour boundaries: the search steps by hour.
/// </summary>
public sealed class VistaConditions
{
    public const int DefaultSearchHours = 24 * 2000; // about 97 Earth days

    public static readonly VistaConditions None = new(0, 0);

    public VistaConditions(ushort minTime, ushort maxTime, IReadOnlyCollection<uint>? allowedWeathers = null, WeatherRateTable? weatherRates = null)
    {
        if (allowedWeathers is { Count: > 0 } && weatherRates is null)
        {
            throw new ArgumentException("A weather requirement needs the zone's weather rate table.", nameof(weatherRates));
        }

        MinTime = minTime;
        MaxTime = maxTime;
        AllowedWeathers = allowedWeathers is { Count: > 0 } ? allowedWeathers.ToHashSet() : null;
        WeatherRates = weatherRates;
    }

    public ushort MinTime { get; }
    public ushort MaxTime { get; }
    public IReadOnlySet<uint>? AllowedWeathers { get; }
    public WeatherRateTable? WeatherRates { get; }

    public bool HasTimeWindow => MinTime != 0 || MaxTime != 0;
    public bool HasWeatherRequirement => AllowedWeathers is not null;
    public bool IsUnconditional => !HasTimeWindow && !HasWeatherRequirement;

    public bool IsTimeOk(TimeSpan eorzeaTimeOfDay)
    {
        if (!HasTimeWindow)
        {
            return true;
        }

        var min = new TimeSpan(MinTime / 100, MinTime % 100, 0);
        var max = new TimeSpan(MaxTime / 100, MaxTime % 100, 59);

        return min <= max
            ? eorzeaTimeOfDay >= min && eorzeaTimeOfDay <= max
            : eorzeaTimeOfDay >= min || eorzeaTimeOfDay <= max;
    }

    public bool IsWeatherOk(DateTimeOffset earth) =>
        AllowedWeathers is null || AllowedWeathers.Contains(WeatherForecast.WeatherAt(WeatherRates!, earth));

    public bool IsAvailableAt(DateTimeOffset earth) =>
        IsTimeOk(EorzeaClock.TimeOfDay(earth)) && IsWeatherOk(earth);

    /// <summary>
    /// The current window if open now, otherwise the next one. Null for unconditional vistas, or if
    /// nothing opens within <paramref name="maxEorzeaHours"/>.
    /// </summary>
    public AvailabilityWindow? FindWindow(DateTimeOffset now, int maxEorzeaHours = DefaultSearchHours)
    {
        if (IsUnconditional)
        {
            return null;
        }

        var hour = TimeSpan.FromMilliseconds(EorzeaClock.EarthMsPerEorzeaHour);
        var cursor = EorzeaClock.FloorToEorzeaHour(now).Add(hour);
        DateTimeOffset start;

        if (IsAvailableAt(now))
        {
            start = now;
        }
        else
        {
            var steps = 0;
            while (!IsAvailableAt(cursor))
            {
                if (++steps > maxEorzeaHours)
                {
                    return null;
                }

                cursor = cursor.Add(hour);
            }

            start = cursor;
            cursor = cursor.Add(hour);
        }

        for (var steps = 0; IsAvailableAt(cursor); steps++)
        {
            if (steps > maxEorzeaHours)
            {
                return null; // never closes: inconsistent data, report as unknown
            }

            cursor = cursor.Add(hour);
        }

        return new AvailabilityWindow(start, cursor);
    }
}
