using System.Collections.Generic;
using System.Linq;

namespace TouristAuto.Domain;

public enum NeedLevel
{
    Required,
    Recommended,
    Optional,
}

public enum NeedState
{
    Ready,

    /// <summary>Installed but not loaded (disabled, outdated, failed to load).</summary>
    Disabled,
    Missing,
}

/// <param name="Repositories">Addresses of its custom repository: the first is added in Dalamud when none is there.
/// Empty when the plugin is in the official repository.</param>
/// <param name="Use">What it does here.</param>
/// <param name="Without">What happens without it.</param>
public sealed record PluginNeed(string InternalName, NeedLevel Level, IReadOnlyList<string> Repositories, string Website, string Use, string Without);

/// <summary>The other plugins this one works with, and whether they are there.</summary>
public static class PluginNeeds
{
    public static IReadOnlyList<PluginNeed> All { get; } =
    [
        new("MappingTheRealm", NeedLevel.Required, ["https://love.puni.sh/ment.json"], "https://github.com/PunishXIV/MappingTheRealm",
            "Does the trips to the vistas.", "Slower trips, with vnavmesh alone."),
        new("vnavmesh", NeedLevel.Required, ["https://puni.sh/api/repository/veyn"], "https://github.com/awgil/ffxiv_navmesh",
            "Plays the jump puzzles, and takes over a trip that MappingTheRealm could not do.", "No jump puzzles, and no second try for a failed trip."),
        new("Lifestream", NeedLevel.Recommended,
            [
                "https://raw.githubusercontent.com/NightmareXIV/MyDalamudPlugins/main/pluginmaster.json",
                "https://github.com/NightmareXIV/MyDalamudPlugins/raw/main/pluginmaster.json",
            ],
            "https://github.com/NightmareXIV/Lifestream",
            "Takes the aethernet in cities.", "16 vistas cannot be reached, longer walks in cities."),
        new("NotificationMaster", NeedLevel.Optional, [], "https://github.com/NightmareXIV/NotificationMaster",
            "Windows notifications before a vista opens or closes.", "Alerts in the game chat only."),
    ];

    /// <param name="installed">Internal name of each installed plugin, and whether it is loaded.</param>
    public static NeedState StateOf(PluginNeed need, IEnumerable<(string InternalName, bool Loaded)> installed)
    {
        var state = NeedState.Missing;
        foreach (var (name, loaded) in installed)
        {
            if (name != need.InternalName)
            {
                continue;
            }

            if (loaded)
            {
                return NeedState.Ready;
            }

            state = NeedState.Disabled;
        }

        return state;
    }

    public static bool BlocksTravel(IReadOnlyCollection<(string InternalName, bool Loaded)> installed) =>
        All.Any(n => n.Level == NeedLevel.Required && StateOf(n, installed) != NeedState.Ready);
}
