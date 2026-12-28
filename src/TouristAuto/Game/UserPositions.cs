using System.IO;
using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// Positions saved in game by the player ("Save my position here"), stored in the plugin config folder
/// (positions.json, same format as Data/vistas.jsonc). They take precedence over the shipped data and can be
/// exported to be merged into Data/vistas.jsonc for everyone.
/// </summary>
public sealed class UserPositions
{
    private readonly PositionStore _store;
    private readonly IPluginLog _log;

    public UserPositions(IDalamudPluginInterface pi, IPluginLog log)
    {
        _log = log;
        _store = new PositionStore(Path.Combine(pi.ConfigDirectory.FullName, "positions.json"));
        if (Problem is { } problem)
        {
            log.Error($"Saved positions not used: {problem}");
        }
    }

    /// <summary>Why the saved positions could not be used when the plugin started, or null.</summary>
    public string? Problem => _store.Problem;

    public int Count => _store.Count;

    public Vector3? Get(Vista vista) => _store.Get(vista.Number);

    /// <summary>Where the emote is played: the position saved by the player, else the corrected one, when it is in the zone
    /// of the vista; else the vista point.</summary>
    public Vector3 TargetFor(Vista vista) => AimFor(vista).Goal;

    /// <summary>A position given for the vista but out of its zone, for a trip that cannot find its way.</summary>
    public Vector3? ApproachFor(Vista vista) => AimFor(vista).Approach;

    private VistaAim AimFor(Vista vista) => VistaAim.For(vista.Zone, vista.LevelPosition, vista.CorrectedPosition, Get(vista));

    /// <returns>Why the position was not saved, or null.</returns>
    public string? Set(Vista vista, Vector3 position)
    {
        var problem = _store.Set(vista.Number, position);
        Log(vista, problem, $"position saved {position}");
        return problem;
    }

    /// <returns>Why the change was not saved, or null.</returns>
    public string? Clear(Vista vista)
    {
        var problem = _store.Remove(vista.Number);
        Log(vista, problem, "saved position forgotten");
        return problem;
    }

    /// <summary>JSON entries ready to paste into Data/vistas.jsonc.</summary>
    public string Export() => _store.Export();

    private void Log(Vista vista, string? problem, string done)
    {
        if (problem is null)
        {
            _log.Info($"#{vista.Number:000}: {done}");
        }
        else
        {
            _log.Error($"#{vista.Number:000}: position not saved, {problem}");
        }
    }
}
