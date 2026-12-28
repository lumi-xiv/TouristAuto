using System;

namespace TouristAuto.Domain;

public enum AlertKind
{
    Opens,
    Closes,
}

/// <summary>Text colours offered for the chat alerts. Saved in the configuration: only add at the end.</summary>
public enum AlertColor
{
    Default,
    Red,
    Green,
    Blue,
    Yellow,
    Purple,
}

/// <summary>When a vista's opening or closing is announced, and how it is written.</summary>
public static class VistaAlerts
{
    /// <summary>Limits of the warning time: at 0 the closing would be missed, the next window being looked for by then.</summary>
    public const int MinLeadSeconds = 10;
    public const int MaxLeadSeconds = 300;

    public static TimeSpan LeadOf(int seconds) => TimeSpan.FromSeconds(Math.Clamp(seconds, MinLeadSeconds, MaxLeadSeconds));

    /// <param name="completed">The game has the vista in the sightseeing log, whether it is simulated or not.</param>
    public static bool Wants(bool completed, bool skipCompleted) => !completed || !skipCompleted;

    /// <summary>The alert whose moment falls after <paramref name="previous"/> and no later than <paramref name="now"/>.</summary>
    public static AlertKind? Due(AvailabilityWindow window, TimeSpan lead, DateTimeOffset previous, DateTimeOffset now)
    {
        if (window.Start > now)
        {
            return Crossed(window.Start - lead) ? AlertKind.Opens : null;
        }

        return Crossed(window.End - lead) ? AlertKind.Closes : null;

        bool Crossed(DateTimeOffset moment) => moment > previous && moment <= now;
    }

    public static string Text(AlertKind kind, int number, string name, TimeSpan left) =>
        $"#{number:000} {name} {(kind == AlertKind.Opens ? "opens" : "closes")} in {DurationFormat.Compact(left)}";

    /// <summary>Row of the game's UIColor sheet, 0 for the colour of the chat channel.</summary>
    public static ushort GameColorOf(AlertColor color) => color switch
    {
        AlertColor.Red => 17,
        AlertColor.Green => 45,
        AlertColor.Blue => 37,
        AlertColor.Yellow => 25,
        AlertColor.Purple => 48,
        _ => 0,
    };
}
