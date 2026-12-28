using System;
using System.Collections.Generic;

namespace TouristAuto.Domain;

public enum TourOutcome
{
    /// <summary>The game logged the vista.</summary>
    Logged,

    /// <summary>Simulated vista (already logged): arrived and emote played.</summary>
    SimulatedOk,

    /// <summary>Stopped at the start of a jump puzzle, as designed.</summary>
    PuzzleStart,

    /// <summary>Not attempted (already logged, locked, closed by time/weather).</summary>
    Skipped,

    Failed,

    /// <summary>Something about the player rather than the vista (see <see cref="Interruption"/>).</summary>
    Interrupted,

    /// <summary>Stopped by the player.</summary>
    Stopped,
}

/// <summary>What interrupted a trip. A tour waits for the end of a fight or a cutscene; the others end it.</summary>
public enum Interruption
{
    None,
    Combat,
    Cutscene,
    KnockedOut,
    Duty,
    LoggedOut,

    /// <summary>MappingTheRealm moves the player for something else.</summary>
    DriverBusy,
}

/// <summary>How one vista went. <paramref name="Step"/> is the navigator step where it ended.</summary>
/// <param name="Setbacks">What made its jump puzzle go on from an earlier point ("fell after point 14"), one per retry.</param>
/// <param name="Cause">What interrupted it, with <see cref="TourOutcome.Interrupted"/>.</param>
/// <param name="Final">Trying again would not change it: no ground to stand on in the zone of the vista.</param>
/// <param name="Margin">From the feet to the nearest side of the zone when the emote was played, negative outside; null when it
/// was not played or the zone is not known.</param>
/// <param name="Unrelated">It failed for a reason that says nothing about the vista: no teleport, a trip stopped elsewhere.</param>
public sealed record TourResult(int Number, string Name, TourOutcome Outcome, string Step, TimeSpan Duration, string? Reason,
    IReadOnlyList<string>? Setbacks = null, Interruption Cause = Interruption.None, bool Final = false, float? Margin = null,
    bool Unrelated = false);

/// <summary>One line of the dry run (route checked without moving).</summary>
public sealed record DryRunEntry(
    int Number,
    string Name,
    string Zone,
    string Route,
    string Access,
    string Position,
    string? Puzzle,
    string? Problem);

public sealed record ReportHeader(string PluginVersion, string DalamudVersion, string GameVersion, string Zone, DateTimeOffset Time);
