using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace TouristAuto.Routes;

/// <summary>
/// The player actions a route needs: jump, sprint, and removing the Sprint and Jog statuses (like a right click on
/// their icon). General action ids checked in the GeneralAction sheet (20/12/2026). Call from the framework thread only.
/// </summary>
public static unsafe class PlayerMoves
{
    public const uint Jump = 2;
    public const uint Sprint = 4;

    public const uint SprintStatus = 50;
    public const uint JogStatus = 4209;

    public static bool CanUse(uint generalAction) =>
        ActionManager.Instance() is var am && am != null && am->GetActionStatus(ActionType.GeneralAction, generalAction) == 0;

    public static bool Use(uint generalAction) =>
        ActionManager.Instance() is var am && am != null && am->UseAction(ActionType.GeneralAction, generalAction);

    public static bool StatusOff(uint statusId) => StatusManager.ExecuteStatusOff(statusId);

    /// <summary>The game's walk mode (the player's own key switches it too), or null when it cannot be read.</summary>
    public static bool? Walking
    {
        get => Control.Instance() is var control && control != null ? control->IsWalking : null;
        set
        {
            if (value is { } walk && Control.Instance() is var control && control != null)
            {
                control->IsWalking = walk;
            }
        }
    }

    /// <summary>Turns the player to face <paramref name="rotation"/> (radians, see <see cref="JumpFacing"/>).</summary>
    public static void Face(IGameObject player, float rotation)
    {
        var gameObject = (GameObjectStruct*)player.Address;
        if (gameObject != null)
        {
            gameObject->SetRotation(rotation);
        }
    }
}
