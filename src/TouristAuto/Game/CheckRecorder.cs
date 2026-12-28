using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Dalamud.Plugin.Services;
using TouristAuto.Domain;
using TouristAuto.Routes;

namespace TouristAuto.Game;

/// <summary>
/// Keeps what every trip of the plugin proves about its vista (<see cref="VistaChecks"/>), whoever started it. The goals
/// and routes are read again at most every two seconds, and never while the player is being moved: a longer frame
/// changes the length of a jump with a run-up.
/// </summary>
public sealed class CheckRecorder : IDisposable
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(2);

    private readonly Navigator _navigator;
    private readonly VistaCatalog _catalog;
    private readonly VistaRoutes _routes;
    private readonly UserPositions _positions;
    private readonly IPluginLog _log;
    private readonly Func<bool> _moving;
    private readonly Func<string?> _checker;
    private readonly VistaChecks _checks;

    private readonly Dictionary<int, string> _ways = [];
    private readonly Dictionary<int, CheckStatus> _statuses = [];
    private DateTime _readAt;

    /// <param name="moving">A trip, a tour, a replay or a recording is running.</param>
    /// <param name="checker">The name that signs a local route once a trip has played it to the end, or null.</param>
    public CheckRecorder(Navigator navigator, VistaCatalog catalog, VistaRoutes routes, UserPositions positions, IPluginLog log,
        ReportLog report, IDictionary<int, VistaCheck> store, Action save, Func<bool> moving,
        Func<string?> checker)
    {
        _navigator = navigator;
        _catalog = catalog;
        _routes = routes;
        _positions = positions;
        _log = log;
        _moving = moving;
        _checker = checker;
        var shipped = LoadShipped(log, report);
        _checks = new VistaChecks(store, shipped, save);
        Read();
        ReportOutdated(shipped, report);
        _navigator.Finished += OnFinished;
    }

    /// <summary>By vista number, for every vista.</summary>
    public IReadOnlyDictionary<int, CheckStatus> Statuses
    {
        get
        {
            if (DateTime.UtcNow - _readAt > ReadEvery && !_moving())
            {
                Read();
            }

            return _statuses;
        }
    }

    /// <summary>Every vista with its check, for the report.</summary>
    public IReadOnlyList<CheckEntry> Entries()
    {
        var statuses = Statuses;
        return _catalog.Vistas.Select(v => new CheckEntry(v.Number, v.Name, statuses[v.Number])).ToList();
    }

    /// <summary>The text to paste in Data/checks.jsonc.</summary>
    public string Export() => CheckFile.Write(Statuses.Select(s => (s.Key, _ways[s.Key], s.Value)));

    public void Dispose() => _navigator.Finished -= OnFinished;

    private void OnFinished(TourResult result)
    {
        if (_navigator.Target is not { } vista || vista.Number != result.Number)
        {
            return;
        }

        // The route as it was played: the navigator resolved it when the trip started.
        var way = VistaChecks.WayOf(_positions.TargetFor(vista), vista.JumpPuzzle?.Route);
        var before = _checks.StatusOf(vista.Number, way);
        _checks.Record(way, result, DateTimeOffset.Now);
        var after = _checks.StatusOf(vista.Number, way);
        _ways[vista.Number] = way;
        _statuses[vista.Number] = after;
        if (after != before)
        {
            var margin = result.Margin is { } m ? string.Create(CultureInfo.InvariantCulture, $", {m:0.00}y from the edge of its zone") : string.Empty;
            _log.Info($"#{vista.Number:000}: check {before.State} -> {after.State}{margin}{(after.Problem is { } problem ? $", {problem}" : string.Empty)}");
        }

        if (_navigator.RoutePlayedThrough && result.Outcome is TourOutcome.Logged or TourOutcome.SimulatedOk
            && after.State is CheckState.Checked or CheckState.Verified)
        {
            SignRoute(vista);
        }
    }

    /// <summary>A local route that led to the vista is checked: no need to say so again in the route editor.</summary>
    private void SignRoute(Vista vista)
    {
        var name = VistaRoutes.NameOf(vista);
        if (!_routes.Store.HasLocal(name) || vista.JumpPuzzle?.Route is not { } played
            || RouteCredit.AfterReplay(_routes.Store.Get(name, vista.TerritoryId).Route, played, _checker(), DateTimeOffset.Now) is not { } route)
        {
            return;
        }

        try
        {
            _routes.Store.Save(route);
            _log.Info($"{name}: route played to the end, {RouteCredit.Line(route)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Warning($"{name}: check not saved, {e.Message}");
        }
    }

    private void Read()
    {
        _readAt = DateTime.UtcNow;
        var local = _routes.Store.LocalNames().ToHashSet();
        foreach (var vista in _catalog.Vistas)
        {
            // Not VistaRoutes.Resolve: it reports a bad file in chat each time.
            var name = VistaRoutes.NameOf(vista);
            var route = local.Contains(name) ? _routes.Store.Get(name, vista.TerritoryId).Route?.Points : vista.JumpPuzzle?.Route;
            var way = VistaChecks.WayOf(_positions.TargetFor(vista), route);
            _ways[vista.Number] = way;
            _statuses[vista.Number] = _checks.StatusOf(vista.Number, way);
        }
    }

    /// <summary>A shipped proof for another goal than the shipped one: the list was not updated with the data.</summary>
    private void ReportOutdated(IReadOnlyDictionary<int, VistaCheck> shipped, ReportLog report)
    {
        var outdated = shipped.Where(s => _ways.GetValueOrDefault(s.Key) != s.Value.Way).Select(s => $"#{s.Key:000}").Order().ToList();
        if (outdated.Count > 0)
        {
            Tell($"checks.jsonc: {string.Join(", ", outdated)} proven with another goal or route than today's, counted as not checked.", _log, report);
        }
    }

    private static IReadOnlyDictionary<int, VistaCheck> LoadShipped(IPluginLog log, ReportLog report)
    {
        try
        {
            using var stream = typeof(CheckRecorder).Assembly.GetManifestResourceStream("TouristAuto.Data.checks.jsonc")
                               ?? throw new FileNotFoundException("Embedded checks.jsonc is missing.");
            using var reader = new StreamReader(stream);
            return CheckFile.Parse(reader.ReadToEnd());
        }
        catch (Exception e)
        {
            Tell($"checks.jsonc could not be loaded, only the vistas checked here count: {e.Message}", log, report);
            return new Dictionary<int, VistaCheck>();
        }
    }

    private static void Tell(string message, IPluginLog log, ReportLog report)
    {
        log.Warning($"[data] {message}");
        report.Add(ReportLevel.Warning, "Checks", message, DateTimeOffset.Now);
    }
}
