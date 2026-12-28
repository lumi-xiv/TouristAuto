using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using Lumina.Excel.Sheets;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// Builds the vista list once from the Adventure sheet and Data/vistas.jsonc, and records every data
/// anomaly found on the way (reported in /touristauto check) instead of skipping it silently.
/// </summary>
public sealed class VistaCatalog
{
    public const int ExpectedVistaCount = 340;

    // Heavensward is not in AdventureExPhase. Quest 67643 "Sights of the North" (TouristMod used 2107 = 67643 - 65536).
    private const int HeavenswardFirst = 80;
    private const int HeavenswardLast = 141;
    private const uint HeavenswardQuest = 67643;

    private readonly List<string> _anomalies = [];
    private readonly VistaZones _zones;

    public VistaCatalog(IDataManager data, IPluginLog log)
    {
        var overrides = LoadOverrides();
        Gates = BuildGates(data);
        _zones = new VistaZones(data);

        var rows = data.GetExcelSheet<Adventure>().ToList();
        if (rows.Count != ExpectedVistaCount)
        {
            Report($"Adventure sheet has {rows.Count} rows, expected {ExpectedVistaCount}.");
        }

        var vistas = new List<Vista>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var vista = Build(index, rows[index], overrides.GetValueOrDefault(index + 1));
            if (vista is not null)
            {
                vistas.Add(vista);
            }
        }

        foreach (var number in overrides.Keys.Where(n => n > rows.Count))
        {
            Report($"vistas.jsonc has an entry for #{number} but the game only has {rows.Count} vistas.");
        }

        Vistas = ResolveLeads(vistas);
        foreach (var anomaly in _anomalies)
        {
            log.Warning($"[data] {anomaly}");
        }
    }

    public IReadOnlyList<Vista> Vistas { get; }
    public ProgressionGates Gates { get; }
    public IReadOnlyList<string> Anomalies => _anomalies;

    private void Report(string message) => _anomalies.Add(message);

    /// <summary>Puzzles done from the end of another one ("after"): their lead is the route of the ones before.</summary>
    private List<Vista> ResolveLeads(List<Vista> vistas)
    {
        var puzzles = vistas.Where(v => v.JumpPuzzle is not null).ToDictionary(v => v.Number, v => v.JumpPuzzle!);
        var resolved = new List<Vista>(vistas.Count);
        foreach (var vista in vistas)
        {
            if (vista.JumpPuzzle is not { After: not null } puzzle)
            {
                resolved.Add(vista);
                continue;
            }

            var lead = RouteChain.LeadParts(vista.Number, puzzles, out var problem);
            if (problem is not null)
            {
                Report(problem);
            }

            resolved.Add(vista with { JumpPuzzle = puzzle with { LeadParts = lead } });
        }

        return resolved;
    }

    private Vista? Build(int index, Adventure row, VistaOverride? correction)
    {
        var number = index + 1;
        if (!row.Level.IsValid || row.Level.RowId == 0)
        {
            Report($"#{number:000}: no Level, vista skipped.");
            return null;
        }

        var level = row.Level.Value;
        var territory = level.Territory.ValueNullable;
        var map = level.Map.ValueNullable;
        if (territory is null || map is null)
        {
            Report($"#{number:000}: Level {level.RowId} has no territory or map, vista skipped.");
            return null;
        }

        var levelPosition = new Vector3(level.X, level.Y, level.Z);
        var conditions = BuildConditions(number, row, territory.Value);
        var zone = _zones.Find(level, territory.Value, out var zoneProblem);
        if (zoneProblem is not null)
        {
            Report($"#{number:000}: zone unknown, {zoneProblem}.");
        }

        return new Vista(
            Index: index,
            Row: row,
            Name: row.Name.ExtractText(),
            TerritoryId: territory.Value.RowId,
            MapId: map.Value.RowId,
            ZoneName: map.Value.PlaceName.ValueNullable?.Name.ExtractText().StripSoftHyphen().FirstCharToUpper() ?? "?",
            LevelPosition: levelPosition,
            Zone: zone,
            CorrectedPosition: correction?.Position,
            EmoteCommand: row.Emote.ValueNullable?.TextCommand.ValueNullable?.Command.ExtractText(),
            Conditions: conditions,
            WeatherText: WeatherText(conditions),
            Comment: correction?.Comment,
            Gate: Gates.For(index),
            AetherCurrentSetId: territory.Value.AetherCurrentCompFlgSet.RowId,
            JumpPuzzle: correction?.JumpPuzzle,
            CanMount: territory.Value.Mount);

        string? WeatherText(VistaConditions c)
        {
            if (c.AllowedWeathers is null)
            {
                return null;
            }

            return string.Join(", ", c.AllowedWeathers.Order().Select(id =>
                _weatherNames.TryGetValue(id, out var name) ? name : $"#{id}"));
        }
    }

    private readonly Dictionary<uint, string> _weatherNames = [];

    private VistaConditions BuildConditions(int number, Adventure row, TerritoryType territory)
    {
        var timed = row.MinTime != 0 || row.MaxTime != 0;
        if (timed && (row.MinTime % 100 != 0 || row.MaxTime % 100 != 59))
        {
            // The availability search steps by Eorzea hour: it needs HH:00 to HH:59 windows.
            Report($"#{number:000}: time window {row.MinTime:0000}-{row.MaxTime:0000} not on full hours, countdowns may be off.");
        }

        if (!ArrWeathers.ByAdventureRow.TryGetValue(row.RowId, out var weathers))
        {
            return new VistaConditions(row.MinTime, row.MaxTime);
        }

        var rate = territory.WeatherRate.ValueNullable;
        if (rate is null)
        {
            Report($"#{number:000}: needs weather {string.Join("/", weathers)} but its zone has no weather table; weather ignored.");
            return new VistaConditions(row.MinTime, row.MaxTime);
        }

        var table = new WeatherRateTable(
            rate.Value.Weather.Select(w => w.RowId).ToArray(),
            rate.Value.Rate.ToArray());

        foreach (var weather in rate.Value.Weather)
        {
            if (weather.ValueNullable is { } w)
            {
                _weatherNames.TryAdd(w.RowId, w.Name.ExtractText());
            }
        }

        // The ARR table lists alternatives ("rain or showers"); some zones only have one of them
        // (#3, #23, #36, #38, #39: showers never happen, checked 20/12/2026). Only a vista none of
        // whose weathers can happen is an anomaly: it would never be available.
        if (!weathers.Any(table.Weathers.Contains))
        {
            Report($"#{number:000}: needs weather {string.Join("/", weathers)}, none of which happens in its zone.");
        }

        return new VistaConditions(row.MinTime, row.MaxTime, weathers, table);
    }

    private ProgressionGates BuildGates(IDataManager data)
    {
        var adventureIndex = data.GetExcelSheet<Adventure>()
            .Select((row, i) => (row.RowId, i))
            .ToDictionary(x => x.RowId, x => x.i);

        var gates = new List<QuestGate>
        {
            new(HeavenswardFirst, HeavenswardLast, HeavenswardQuest,
                data.GetExcelSheet<Quest>().GetRowOrDefault(HeavenswardQuest)?.Name.ExtractText() ?? "?"),
        };

        foreach (var phase in data.GetExcelSheet<AdventureExPhase>())
        {
            if (!adventureIndex.TryGetValue(phase.AdventureBegin.RowId, out var first)
                || !adventureIndex.TryGetValue(phase.AdventureEnd.RowId, out var last))
            {
                Report($"AdventureExPhase {phase.RowId}: begin/end rows {phase.AdventureBegin.RowId}/{phase.AdventureEnd.RowId} not found in Adventure.");
                continue;
            }

            gates.Add(new QuestGate(first, last, phase.Quest.RowId, phase.Quest.ValueNullable?.Name.ExtractText() ?? "?"));
        }

        try
        {
            return new ProgressionGates(gates);
        }
        catch (ArgumentException e)
        {
            Report($"Unlock quest ranges are inconsistent ({e.Message}); no vista is treated as quest-locked.");
            return new ProgressionGates([]);
        }
    }

    private Dictionary<int, VistaOverride> LoadOverrides()
    {
        try
        {
            using var stream = typeof(VistaCatalog).Assembly.GetManifestResourceStream("TouristAuto.Data.vistas.jsonc")
                               ?? throw new FileNotFoundException("Embedded vistas.jsonc is missing.");
            using var reader = new StreamReader(stream);
            return new Dictionary<int, VistaOverride>(VistaOverrides.Parse(reader.ReadToEnd()));
        }
        catch (Exception e)
        {
            Report($"vistas.jsonc could not be loaded, no position corrections applied: {e.Message}");
            return [];
        }
    }
}
