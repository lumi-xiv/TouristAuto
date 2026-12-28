using System.Numerics;
using Lumina.Excel.Sheets;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>One sightseeing log entry, resolved from game data and corrections.</summary>
/// <param name="LevelPosition">The vista point of the game, centre of its zone.</param>
/// <param name="Zone">Where the game accepts the emote; null when it could not be read.</param>
/// <param name="CorrectedPosition">Shipped with the plugin (see <see cref="VistaAim"/> for what it is used for).</param>
public sealed record Vista(
    int Index,
    Adventure Row,
    string Name,
    uint TerritoryId,
    uint MapId,
    string ZoneName,
    Vector3 LevelPosition,
    VistaZone? Zone,
    Vector3? CorrectedPosition,
    string? EmoteCommand,
    VistaConditions Conditions,
    string? WeatherText,
    string? Comment,
    VistaGate Gate,
    uint AetherCurrentSetId,
    JumpPuzzle? JumpPuzzle,
    bool CanMount)
{
    public int Number => Index + 1;
    public bool IsArr => Index < ProgressionGates.ArrVistaCount;

    public string? TimeText => Conditions.HasTimeWindow
        ? $"{Conditions.MinTime / 100:00}:{Conditions.MinTime % 100:00} to {Conditions.MaxTime / 100:00}:{Conditions.MaxTime % 100:00}"
        : null;
}
