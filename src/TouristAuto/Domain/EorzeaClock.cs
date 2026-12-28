using System;

namespace TouristAuto.Domain;

/// <summary>
/// Eorzea time: 1 Eorzea hour = 175 Earth seconds, 1 Eorzea day = 4200 Earth seconds,
/// both counted from the Unix epoch. All arithmetic stays in integer milliseconds.
/// </summary>
public static class EorzeaClock
{
    public const long EarthMsPerEorzeaHour = 175_000;
    public const long EarthMsPerEorzeaDay = 24 * EarthMsPerEorzeaHour;

    public static TimeSpan TimeOfDay(DateTimeOffset earth)
    {
        var earthMsIntoDay = Mod(earth.ToUnixTimeMilliseconds(), EarthMsPerEorzeaDay);
        // Eorzea runs 144/7 times faster than Earth (3600 / 175).
        return TimeSpan.FromMilliseconds(earthMsIntoDay * 144 / 7);
    }

    public static DateTimeOffset FloorToEorzeaHour(DateTimeOffset earth)
    {
        var ms = earth.ToUnixTimeMilliseconds();
        return DateTimeOffset.FromUnixTimeMilliseconds(ms - Mod(ms, EarthMsPerEorzeaHour));
    }

    /// <summary>Earth time at which the given Eorzea hour starts, on the Eorzea day containing <paramref name="earth"/>.</summary>
    public static DateTimeOffset EarthTimeOfHour(DateTimeOffset earth, int eorzeaHour)
    {
        var ms = earth.ToUnixTimeMilliseconds();
        var dayStart = ms - Mod(ms, EarthMsPerEorzeaDay);
        return DateTimeOffset.FromUnixTimeMilliseconds(dayStart + (eorzeaHour * EarthMsPerEorzeaHour));
    }

    private static long Mod(long value, long divisor) => ((value % divisor) + divisor) % divisor;
}
