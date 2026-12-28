using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace TouristAuto.Game;

/// <summary>
/// The few game actions the navigator needs. General action ids checked in the GeneralAction sheet
/// (20/12/2026). Call from the framework thread only.
/// </summary>
public static unsafe class GameActions
{
    public const uint Jump = 2;
    public const uint Sprint = 4;
    public const uint MountRoulette = 9;
    public const uint Dismount = 23;
    public const uint FlyingMountRoulette = 24;

    private const int MaxCommandLength = 100;

    public static bool CanUseGeneral(uint id) =>
        ActionManager.Instance() is var am && am != null && am->GetActionStatus(ActionType.GeneralAction, id) == 0;

    /// <summary>0 when the action can be used now, else the game's reason (a LogMessage row id); null without the action manager.</summary>
    public static uint? GeneralStatus(uint id) =>
        ActionManager.Instance() is var am && am != null ? am->GetActionStatus(ActionType.GeneralAction, id) : null;

    public static bool UseGeneral(uint id) =>
        ActionManager.Instance() is var am && am != null && am->UseAction(ActionType.GeneralAction, id);

    /// <summary>Asks the game to remove a status from the player, like a right click on its icon (Jog, Sprint).</summary>
    public static bool StatusOff(uint statusId) => StatusManager.ExecuteStatusOff(statusId);

    /// <summary>Same as <see cref="GeneralStatus"/>, for a given mount.</summary>
    public static uint? MountStatus(uint mountId) =>
        ActionManager.Instance() is var am && am != null ? am->GetActionStatus(ActionType.Mount, mountId) : null;

    public static bool UseMount(uint mountId) =>
        ActionManager.Instance() is var am && am != null && am->UseAction(ActionType.Mount, mountId);

    /// <summary>
    /// Sends a text command as if typed in the chat box. Only short single-line commands starting with "/" are
    /// accepted (the vista emotes come from game data); anything else is refused, never sent as chat text.
    /// </summary>
    public static bool SendCommand(string command)
    {
        if (command.Length is 0 or > MaxCommandLength || command[0] != '/' || command.Contains('\n') || command.Contains('\r'))
        {
            return false;
        }

        var ui = UIModule.Instance();
        if (ui == null)
        {
            return false;
        }

        var text = Utf8String.FromString(command);
        try
        {
            ui->ProcessChatBoxEntry(text);
        }
        finally
        {
            text->Dtor(true);
        }

        return true;
    }
}
