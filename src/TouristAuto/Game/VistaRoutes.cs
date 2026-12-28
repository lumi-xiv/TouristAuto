using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using TouristAuto.Domain;
using TouristAuto.Routes;

namespace TouristAuto.Game;

/// <summary>
/// The jump routes of the vistas, through the Routes module: a route recorded or edited in game
/// (<c>routes/vista-NNN.json</c>) takes the place of the one in vistas.jsonc at the next trip, without rebuilding.
/// A local file that cannot be used is reported in chat and in the report, and the built-in route is used.
/// </summary>
public sealed class VistaRoutes
{
    private readonly VistaCatalog _catalog;
    private readonly IChatGui _chat;
    private readonly ReportLog _report;
    private readonly Dictionary<string, Vista> _byName;

    /// <param name="directory">Folder of the local route files (pluginConfigs/TouristAuto/routes).</param>
    public VistaRoutes(VistaCatalog catalog, string directory, IChatGui chat, ReportLog report)
    {
        _catalog = catalog;
        _chat = chat;
        _report = report;
        _byName = catalog.Vistas.ToDictionary(NameOf);
        Store = new RouteStore(directory, BuiltIn);
    }

    public RouteStore Store { get; }

    public static string NameOf(Vista vista) => VistaRouteName.Of(vista.Number);

    /// <summary>The vista a route leads to, for the drawing: the game may no longer mark it (vista already logged).</summary>
    public RouteGoal? GoalOf(string name) =>
        _byName.TryGetValue(name, out var vista) ? new RouteGoal(vista.LevelPosition, $"Vista #{vista.Number:000}") : null;

    /// <summary>The route shipped in vistas.jsonc under that name, for the store.</summary>
    public Route? BuiltIn(string name) =>
        _byName.TryGetValue(name, out var vista) && vista.JumpPuzzle is { Route: { } points } puzzle
            ? new Route(name, vista.TerritoryId, points) { Author = puzzle.Author, Checked = puzzle.Checked }
            : null;

    /// <summary>The vista with its jump puzzle as it stands now: local route first, "after" chain recomputed.</summary>
    public Vista Resolve(Vista vista, out RouteSource source)
    {
        var puzzle = Merge(vista, out source);
        if (puzzle is { After: not null })
        {
            var puzzles = new Dictionary<int, JumpPuzzle> { [vista.Number] = puzzle };
            var current = puzzle;
            while (current.After is { } before && !puzzles.ContainsKey(before)
                   && _catalog.Vistas.FirstOrDefault(v => v.Number == before) is { } previous
                   && Merge(previous, out _) is { } previousPuzzle)
            {
                puzzles[before] = previousPuzzle;
                current = previousPuzzle;
            }

            var lead = RouteChain.LeadParts(vista.Number, puzzles, out var problem);
            if (problem is not null)
            {
                Report(problem);
            }

            puzzle = puzzle with { LeadParts = lead };
        }
        else if (puzzle is not null)
        {
            puzzle = puzzle with { LeadParts = null };
        }

        return vista with { JumpPuzzle = puzzle };
    }

    private JumpPuzzle? Merge(Vista vista, out RouteSource source)
    {
        var found = Store.Get(NameOf(vista), vista.TerritoryId);
        if (found.Error is { } error)
        {
            Report($"#{vista.Number:000}: {error}");
        }

        source = found.Source;
        return PuzzleMerge.With(vista.JumpPuzzle, found.Source == RouteSource.Local ? found.Route!.Points : null);
    }

    private void Report(string message)
    {
        _chat.PrintError(message, "TouristAuto");
        _report.Add(ReportLevel.Warning, "Routes", message, DateTimeOffset.Now);
    }
}
