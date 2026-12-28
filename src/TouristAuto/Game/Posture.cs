using System;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel.Sheets;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>Gets the player up from a chair or the ground before a trip (rules in <see cref="StandUpAttempts"/>).</summary>
public sealed class Posture(IObjectTable objects, ICondition condition, IDataManager data, IPluginLog log)
{
    /// <summary>Sits down or gets up, for a posture taken without a known emote.</summary>
    private const string Sit = "/sit";

    private readonly StandUpAttempts _attempts = new();

    /// <summary>Seated or lying, on a chair or on the ground.</summary>
    public bool IsSeated => condition[ConditionFlag.InThatPosition];

    /// <summary>Call it every frame until it is true: up, or nothing worked.</summary>
    public bool StandUp()
    {
        switch (_attempts.Next(IsSeated, TimeSpan.FromMilliseconds(Environment.TickCount64)))
        {
            case StandUpAction.Standing:
                return true;
            case StandUpAction.Emote:
                var command = EmoteCommand() ?? Sit;
                log.Info($"seated: getting up with {command}");
                GameActions.SendCommand(command);
                return false;
            case StandUpAction.Jump:
                log.Info("still seated: getting up with a jump");
                GameActions.UseGeneral(GameActions.Jump);
                return false;
            case StandUpAction.GiveUp:
                log.Warning("still seated, going on anyway");
                return true;
            default:
                return false;
        }
    }

    /// <summary>The emote that keeps the player seated.</summary>
    private unsafe string? EmoteCommand()
    {
        if (objects.LocalPlayer is not { Address: not 0 } player)
        {
            return null;
        }

        var emote = ((Character*)player.Address)->EmoteController.EmoteId;
        var command = emote == 0 ? null : data.GetExcelSheet<Emote>().GetRowOrDefault(emote)?.TextCommand.ValueNullable?.Command.ExtractText();
        return string.IsNullOrEmpty(command) ? null : command;
    }
}
