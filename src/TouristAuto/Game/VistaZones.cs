using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Plugin.Services;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using Lumina.Excel.Sheets;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// Reads the zones where the game accepts the vista emotes, from the layout file of each map ("planlive.lgb"): the
/// event range that has the same id as the Level row of the vista. All of them take about 15 ms (26/12/2026).
/// </summary>
public sealed class VistaZones(IDataManager data)
{
    private readonly Dictionary<string, Dictionary<uint, LayerCommon.InstanceObject>> _ranges = [];

    /// <param name="problem">Why the zone is unknown, with <c>null</c>.</param>
    public VistaZone? Find(Level level, TerritoryType territory, out string? problem)
    {
        var path = LayoutPath(territory.Bg.ExtractText());
        if (path is null)
        {
            problem = $"territory {territory.RowId} has no layout path";
            return null;
        }

        Dictionary<uint, LayerCommon.InstanceObject> ranges;
        try
        {
            ranges = RangesOf(path);
        }
        catch (Exception e)
        {
            // A layout Lumina cannot read any more after a game update: the plugin still works without the zones.
            _ranges[path] = [];
            problem = $"{path} could not be read ({e.GetType().Name}: {e.Message})";
            return null;
        }

        if (!ranges.TryGetValue(level.RowId, out var range))
        {
            problem = $"event range {level.RowId} is not in {path}";
            return null;
        }

        var box = ((LayerCommon.EventRangeInstanceObject)range.Object).ParentData;
        ZoneShape? shape = box.TriggerBoxShape switch
        {
            TriggerBoxShape.TriggerBoxShapeBox => ZoneShape.Box,
            TriggerBoxShape.TriggerBoxShapeCylinder => ZoneShape.Cylinder,
            _ => null,
        };
        var at = range.Transform.Translation;
        var half = range.Transform.Scale;
        if (shape is null || half.X <= 0 || half.Y <= 0 || half.Z <= 0)
        {
            problem = $"event range {level.RowId} has an unexpected shape ({box.TriggerBoxShape}, {half.X} {half.Y} {half.Z})";
            return null;
        }

        problem = null;
        return new VistaZone(new Vector3(at.X, at.Y, at.Z), new Vector3(half.X, half.Y, half.Z), range.Transform.Rotation.Y, shape.Value);
    }

    /// <returns>"bg/ffxiv/sea_s1/fld/s1f1/level/planlive.lgb" for "ffxiv/sea_s1/fld/s1f1/level/s1f1".</returns>
    private static string? LayoutPath(string bg)
    {
        const string Folder = "/level/";
        var end = bg.IndexOf(Folder, StringComparison.Ordinal);
        return end < 0 ? null : $"bg/{bg[..(end + Folder.Length)]}planlive.lgb";
    }

    private Dictionary<uint, LayerCommon.InstanceObject> RangesOf(string path)
    {
        if (_ranges.TryGetValue(path, out var known))
        {
            return known;
        }

        var ranges = new Dictionary<uint, LayerCommon.InstanceObject>();
        var objects = data.GetFile<LgbFile>(path)?.Layers.SelectMany(l => l.InstanceObjects) ?? [];
        foreach (var range in objects.Where(o => o.AssetType == LayerEntryType.EventRange && o.Object is LayerCommon.EventRangeInstanceObject))
        {
            ranges.TryAdd(range.InstanceId, range);
        }

        return _ranges[path] = ranges;
    }
}
