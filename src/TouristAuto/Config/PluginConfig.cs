using System;
using System.Collections.Generic;
using Dalamud.Configuration;
using Dalamud.Game.Text;
using TouristAuto.Domain;
using TouristAuto.Routes;

namespace TouristAuto.Config;

[Serializable]
public sealed class PluginConfig : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public SortMode SortMode { get; set; } = SortMode.Number;
    public bool ShowFinished { get; set; } = true;

    /// <summary>Show vistas whose time or weather condition is not met right now.</summary>
    public bool ShowUnavailable { get; set; } = true;

    /// <summary>Show vistas not unlocked yet by progression (ARR #21-80, expansion quests).</summary>
    public bool ShowLocked { get; set; } = false;

    public bool OnlyShowCurrentZone { get; set; } = false;
    public bool ShowTimeUntilAvailable { get; set; } = true;
    public bool ShowTimeLeft { get; set; } = true;
    public bool ShowArrMarkers { get; set; } = true;

    /// <summary>Warn before a vista opens or closes.</summary>
    public bool Notify { get; set; } = true;
    public int NotifyLeadSeconds { get; set; } = 60;

    /// <summary>No alerts for the vistas the game has in the sightseeing log, simulated ones included.</summary>
    public bool AlertSkipCompleted { get; set; } = true;
    public bool AlertInChat { get; set; } = true;

    /// <summary>Write the alerts in the chat channel chosen in Dalamud for all plugins, not in <see cref="AlertChannel"/>.</summary>
    public bool AlertInDalamudChannel { get; set; } = true;
    public XivChatType AlertChannel { get; set; } = XivChatType.Echo;
    public AlertColor OpensColor { get; set; } = AlertColor.Green;
    public AlertColor ClosesColor { get; set; } = AlertColor.Yellow;

    /// <summary>End the chat alerts with a link that opens the map on the vista.</summary>
    public bool AlertMapLink { get; set; } = true;

    /// <summary>Chat sound of the game played with an alert, 1 to 16 as in &lt;se.1&gt;; 0: none.</summary>
    public uint OpensSound { get; set; }
    public uint ClosesSound { get; set; }

    /// <summary>Length of the pause started by the snooze button.</summary>
    public int SnoozeMinutes { get; set; } = 30;

    /// <summary>Also show the alerts as Windows notifications (needs NotificationMaster).</summary>
    public bool AlertInWindows { get; set; } = true;

    public bool OpenOnStart { get; set; } = false;

    /// <summary>0-based indices of logged vistas replayed as if not done (test bench).</summary>
    public List<int> SimulatedVistas { get; set; } = [];

    /// <summary>Mount to use; 0 = mount roulette (flying roulette when flying is unlocked).</summary>
    public uint MountId { get; set; }

    /// <summary>Pause before every travel step until the player presses Continue (test bench).</summary>
    public bool StepMode { get; set; }

    /// <summary>Name that signs the routes recorded or edited in game ("Lumi"); empty: routes are not signed.</summary>
    public string RouteAuthor { get; set; } = string.Empty;

    /// <summary>After a fall in a jump puzzle, go back to a point of its route and go on, instead of ending the trip.</summary>
    public bool ResumePuzzles { get; set; } = true;

    /// <summary>A tour replays a simulated vista only when its time and weather are right (test bench).</summary>
    public bool SimulatedFollowWindows { get; set; }

    /// <summary>A tour stops when nothing opens within this many minutes; 0: it waits as long as needed.</summary>
    public int TourWaitMinutes { get; set; } = 30;

    /// <summary>Windows does not turn the screen off during a tour (see ScreenAwake).</summary>
    public bool KeepScreenOn { get; set; } = true;

    /// <summary>How long trips take on this PC, learned from the tours.</summary>
    public TripTimes TripTimes { get; set; } = new();

    /// <summary>The tour stopped before its end, if any.</summary>
    public SavedTour? SavedTour { get; set; }

    /// <summary>Game frame limits lifted for a jump puzzle and not put back yet, with the player's value (see
    /// FrameLimits).</summary>
    public Dictionary<string, uint> LiftedFrameLimits { get; set; } = [];

    /// <summary>Full tries of each jump route, by route name (see RouteTally).</summary>
    public Dictionary<string, RouteTallyEntry> RouteTallies { get; set; } = [];

    /// <summary>What the trips showed about each vista, by vista number (see VistaChecks). About the places, whatever the character.</summary>
    public Dictionary<int, VistaCheck> Checks { get; set; } = [];

    /// <summary>Summary of the last "Run all" of the jump puzzles, and when it ended.</summary>
    public string? LastPuzzleRun { get; set; }
    public DateTimeOffset? LastPuzzleRunAt { get; set; }
}

/// <summary>What is left of a tour, to go on later. What was done since then is read in the game.</summary>
[Serializable]
public sealed class SavedTour
{
    /// <summary>The character it was started with: another one has another sightseeing log.</summary>
    public ulong CharacterId { get; set; }
    public string Label { get; set; } = string.Empty;

    /// <summary>0-based indices.</summary>
    public List<int> Vistas { get; set; } = [];
}

public enum SortMode
{
    Number,
    Zone,
}
