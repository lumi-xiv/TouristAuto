using System.Linq;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// What the logged-in character has done: logged vistas, unlocked groups, flying per zone.
/// <see cref="IsComplete"/> honours the test bench simulation; <see cref="IsLoggedByGame"/> is the real state.
/// </summary>
public sealed class PlayerProgress(IUnlockState unlockState, IDataManager data, IClientState clientState, VistaCatalog catalog,
    SimulationSet simulation)
{
    public bool IsLoggedIn => clientState.IsLoggedIn;

    public bool IsLoggedByGame(Vista vista) => IsLoggedIn && unlockState.IsAdventureComplete(vista.Row);

    public bool IsSimulated(Vista vista) => simulation.IsSimulated(vista.Index);

    public bool IsComplete(Vista vista) => simulation.EffectiveComplete(vista.Index, IsLoggedByGame(vista));

    public bool IsUnlocked(Vista vista) => vista.Gate.Kind switch
    {
        GateKind.None => true,
        GateKind.ArrFirstTwenty => IsLoggedIn && ArrUnlock.SecondPartOpen(LogState(), catalog.Vistas
            .Any(v => v.Gate.Kind == GateKind.ArrFirstTwenty && IsLoggedByGame(v))),
        GateKind.Quest => IsLoggedIn
                          && data.GetExcelSheet<Quest>().GetRowOrDefault(vista.Gate.QuestId) is { } quest
                          && unlockState.IsQuestCompleted(quest),
        _ => true,
    };

    /// <summary>State of the sightseeing log kept by the game (see <see cref="ArrUnlock"/>).</summary>
    public static unsafe byte LogState()
    {
        var state = PlayerState.Instance();
        return state == null ? (byte)0 : state->SightseeingLogUnlockState;
    }

    public bool CanFly(Vista vista) =>
        IsLoggedIn
        && vista.AetherCurrentSetId != 0
        && data.GetExcelSheet<AetherCurrentCompFlgSet>().GetRowOrDefault(vista.AetherCurrentSetId) is { } set
        && unlockState.IsAetherCurrentCompFlgSetUnlocked(set);
}
