using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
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
    private readonly string _path;
    private readonly IPluginLog _log;
    private readonly Dictionary<int, Vector3> _positions = [];

    public UserPositions(IDalamudPluginInterface pi, IPluginLog log)
    {
        _log = log;
        _path = Path.Combine(pi.ConfigDirectory.FullName, "positions.json");

        if (!File.Exists(_path))
        {
            return;
        }

        try
        {
            foreach (var (number, entry) in VistaOverrides.Parse(File.ReadAllText(_path)))
            {
                if (entry.Position is { } p)
                {
                    _positions[number] = p;
                }
            }
        }
        catch (Exception e)
        {
            // Keep the broken file for inspection instead of overwriting it with an empty one.
            log.Error(e, $"{_path} is invalid, saved positions ignored");
            File.Move(_path, _path + ".invalid-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture), overwrite: true);
        }
    }

    public int Count => _positions.Count;

    public Vector3? Get(Vista vista) => _positions.TryGetValue(vista.Number, out var p) ? p : null;

    /// <summary>Where the emote is played: the position saved by the player, else the corrected one, when it is in the zone
    /// of the vista; else the vista point.</summary>
    public Vector3 TargetFor(Vista vista) => AimFor(vista).Goal;

    /// <summary>A position given for the vista but out of its zone, for a trip that cannot find its way.</summary>
    public Vector3? ApproachFor(Vista vista) => AimFor(vista).Approach;

    private VistaAim AimFor(Vista vista) => VistaAim.For(vista.Zone, vista.LevelPosition, vista.CorrectedPosition, Get(vista));

    public void Set(Vista vista, Vector3 position)
    {
        _positions[vista.Number] = position;
        Save();
        _log.Info($"#{vista.Number:000}: position saved {position}");
    }

    public void Clear(Vista vista)
    {
        if (_positions.Remove(vista.Number))
        {
            Save();
        }
    }

    /// <summary>JSON entries ready to paste into Data/vistas.jsonc.</summary>
    public string Export()
    {
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"vistas\": {");
        var lines = _positions.OrderBy(p => p.Key).Select(p => string.Create(CultureInfo.InvariantCulture,
            $"    \"{p.Key}\": {{ \"position\": [{p.Value.X:0.###}, {p.Value.Y:0.###}, {p.Value.Z:0.###}] }}"));
        sb.AppendLine(string.Join("," + Environment.NewLine, lines));
        sb.AppendLine("  }");
        sb.Append('}');
        return sb.ToString();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, Export());
        }
        catch (Exception e)
        {
            _log.Error(e, $"Could not save {_path}");
        }
    }
}
