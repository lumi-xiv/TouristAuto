using System;
using System.Collections.Generic;

namespace TouristAuto.Domain;

/// <summary>A pause of the alerts, for a chosen time. Not saved: a restart ends it.</summary>
public sealed class Snooze
{
    public static IReadOnlyList<int> Minutes { get; } = [5, 15, 30, 60, 120];

    private DateTimeOffset? _until;

    public void Start(TimeSpan duration, DateTimeOffset now) => _until = now + duration;

    public void Stop() => _until = null;

    /// <summary>Time left, or null when the alerts are not paused.</summary>
    public TimeSpan? Left(DateTimeOffset now) => _until - now is { } left && left > TimeSpan.Zero ? left : null;

    public static string NameOf(int minutes) => minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h";
}
