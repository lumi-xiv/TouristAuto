using System;

namespace TouristAuto.Domain;

public static class DurationFormat
{
    /// <summary>"13 min", "4 h 15": to the minute under an hour, to five minutes above.</summary>
    public static string Rough(TimeSpan span)
    {
        var minutes = (int)Math.Max(1, Math.Round(span.TotalMinutes));
        if (minutes < 60)
        {
            return $"{minutes} min";
        }

        minutes = (int)Math.Round(minutes / 5.0) * 5;
        return minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60:00}";
    }

    /// <summary>"mm:ss" under an hour, "hh:mm:ss" above (hours can exceed 24). Negative durations show as 00:00.</summary>
    public static string Compact(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        var hours = (long)span.TotalHours;
        return hours > 0
            ? $"{hours:00}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes:00}:{span.Seconds:00}";
    }
}
