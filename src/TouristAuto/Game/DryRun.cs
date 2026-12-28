using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// Checks the route of every vista without moving: aetheryte and aethernet shard, access (fly, mount, walk),
/// position source, jump puzzle. Walkable ground can only be checked in the current zone (vnavmesh loads the
/// mesh of the zone you are in).
/// </summary>
public sealed class DryRun(
    VistaCatalog catalog,
    PlayerProgress progress,
    AetheryteLocator aetherytes,
    UserPositions positions,
    WalkableFinder walkable,
    VnavIpc vnav,
    IClientState clientState,
    ReportLog report,
    VistaRoutes routes)
{
    public IReadOnlyList<DryRunEntry> Run()
    {
        var territory = clientState.TerritoryType;
        var meshReady = vnav.IsReady();
        var entries = catalog.Vistas.Select(v => Check(routes.Resolve(v, out _), territory, meshReady)).ToList();

        var problems = entries.Count(e => e.Problem is not null);
        var approaches = catalog.Vistas.Count(v => positions.ApproachFor(v) is not null);
        var zones = catalog.Vistas.Count(v => v.Zone is not null);
        report.Add(problems == 0 ? ReportLevel.Info : ReportLevel.Warning, "Dry run",
            $"{entries.Count} vistas checked, {zones} zones known, {approaches} positions out of their zone (used as approaches), {problems} problems" + (meshReady ? string.Empty : " (navmesh not ready: walkable ground not checked)"),
            DateTimeOffset.Now);
        return entries;
    }

    private DryRunEntry Check(Vista vista, uint territory, bool meshReady)
    {
        var problems = new List<string>();
        var target = positions.TargetFor(vista);
        var sameZone = vista.TerritoryId == territory;

        string route;
        if (sameZone)
        {
            route = "here";
        }
        else if (aetherytes.RouteTo(vista.TerritoryId, target, Teleporter.IsAttuned, out var reason) is { } r)
        {
            route = string.Join(" > ", new[] { r.Teleport, r.Shard }.OfType<AetheryteSpot>().Select(s => s.Name));
        }
        else
        {
            route = "-";
            problems.Add($"no route ({reason})");
        }

        if (!progress.IsUnlocked(vista))
        {
            problems.Add("locked");
        }

        var canFly = progress.CanFly(vista);
        var access = canFly ? "fly" : vista.CanMount ? "mount" : "walk";
        var approach = positions.ApproachFor(vista);
        var position = target == vista.LevelPosition ? "game" : target == positions.Get(vista) ? "saved" : "data";
        if (approach is { } off)
        {
            position += $" + approach ({vista.Zone?.Problem(off)})";
        }

        string? puzzle = null;
        if (vista.JumpPuzzle is { } jump)
        {
            // Same order as the navigator: a recorded route wins over a saved position.
            var first = jump.Lead is [var lead, ..] ? lead : jump.Route is [var own, ..] ? own : null;
            var start = first?.At ?? positions.Get(vista) ?? jump.Start;
            puzzle = jump.Route is { } r
                ? $"route, {r.Count(p => p.Jump)} jumps" + (jump.After is { } after ? $", after #{after:000}" : string.Empty)
                : start is null ? "no start" : "start known";
            if (jump.After is not null && jump.Lead is null)
            {
                problems.Add($"comes after #{jump.After:000}, which has no recorded route");
            }
            if (start is null)
            {
                problems.Add("jump puzzle without a start point");
            }
            else
            {
                target = start.Value;
            }
        }

        if (sameZone && meshReady && !canFly)
        {
            if (walkable.Find(vista, target) is not { } floor)
            {
                problems.Add("no walkable ground near the vista point");
            }
            else if (SpotCheck.Problem(target, floor) is { } spot)
            {
                problems.Add(spot);
            }
        }

        return new DryRunEntry(vista.Number, vista.Name, vista.ZoneName, route, access, position, puzzle,
            problems.Count == 0 ? null : string.Join("; ", problems));
    }
}
