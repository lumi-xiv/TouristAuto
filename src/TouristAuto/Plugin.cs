using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using TouristAuto.Config;
using TouristAuto.Domain;
using TouristAuto.Game;
using TouristAuto.Routes;
using TouristAuto.Ui;

namespace TouristAuto;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/touristauto";
    private const string CommandAlias = "/tauto";

    private readonly IDalamudPluginInterface _pi;
    private readonly ICommandManager _commands;
    private readonly IChatGui _chat;
    private readonly IClientState _clientState;
    private readonly IPluginLog _log;
    private readonly PluginConfig _config;

    /// <summary>The settings file could not be read nor copied aside: it is not written, to lose nothing.</summary>
    private readonly bool _keepConfigFile;
    private readonly VistaCatalog _catalog;
    private readonly VfxService _vfx;
    private readonly MarkerService _markers;
    private readonly VistaUnlockHook _unlockHook;
    private readonly Notifier _notifier;
    private readonly Navigator _navigator;
    private readonly ReportLog _report;
    private readonly TourRunner _tour;
    private readonly AutoTour _autoTour;
    private readonly CheckRecorder _checks;
    private readonly DryRun _dryRun;
    private readonly RouteRecording _recording;
    private readonly VistaRoutes _routes;
    private readonly RouteOverlay _overlay;
    private readonly RouteBench _bench;
    private readonly ResumeCheck _resumeCheck;
    private readonly RouteEditorWindow _editor;
    private readonly WindowSystem _windows = new("TouristAuto");
    private readonly MainWindow _mainWindow;
    private readonly ReportWindow _reportWindow;
    private readonly PluginsWindow _pluginsWindow;
    private readonly PuzzlesWindow _puzzlesWindow;
    private readonly TourWindow _tourWindow;
    private readonly FrameLimits _frameLimits;
    private readonly ScreenAwake _screen;

    public Plugin(
        IDalamudPluginInterface pi,
        ICommandManager commands,
        IDataManager data,
        IPluginLog log,
        IClientState clientState,
        IPlayerState playerState,
        IObjectTable objects,
        IFramework framework,
        IGameGui gameGui,
        IGameInteropProvider interop,
        IUnlockState unlockState,
        IChatGui chat,
        ICondition condition,
        IGameConfig gameConfig)
    {
        _pi = pi;
        _commands = commands;
        _chat = chat;
        _clientState = clientState;
        _log = log;
        _config = LoadConfig(pi, log, out var configProblem, out _keepConfigFile);

        _catalog = new VistaCatalog(data, log);
        var simulation = new SimulationSet(_config.SimulatedVistas, SaveConfig);
        var progress = new PlayerProgress(unlockState, data, clientState, _catalog, simulation);
        var availability = new AvailabilityCache();
        var vnav = new VnavIpc(pi, log);
        var lifestream = new LifestreamIpc(pi, log);

        _vfx = new VfxService(framework, log, interop);
        _markers = new MarkerService(framework, clientState, _config, _catalog, progress, _vfx);
        _unlockHook = new VistaUnlockHook(interop, log, _markers);
        var positions = new UserPositions(pi, log);
        _notifier = new Notifier(framework, chat, log, pi, _config, _catalog, progress, availability, positions);
        _report = new ReportLog();
        foreach (var anomaly in _catalog.Anomalies)
        {
            _report.Add(ReportLevel.Warning, "Catalog", anomaly, DateTimeOffset.Now);
        }

        if (configProblem is not null)
        {
            Warn("Settings", configProblem);
        }

        if (positions.Problem is { } positionsProblem)
        {
            Warn("Positions", $"Your saved positions are not used: {positionsProblem}.");
        }

        if (!_vfx.IsAvailable)
        {
            _report.Add(ReportLevel.Warning, "Markers", "The game's marker functions were not found (game update?): no markers on the ARR vistas.", DateTimeOffset.Now);
        }

        var walkable = new WalkableFinder(vnav, log);
        var aetherytes = new AetheryteLocator(data);
        var vnavPath = new VnavPath(pi, log);
        _frameLimits = new FrameLimits(gameConfig, log, _config.LiftedFrameLimits, SaveConfig);
        _frameLimits.Restore(); // the game stopped in the middle of a jump puzzle
        var runner = new RouteRunner(objects, condition, log, vnavPath, _frameLimits);
        _routes = new VistaRoutes(_catalog, Path.Combine(pi.ConfigDirectory.FullName, "routes"), chat, _report);
        var tally = new RouteTally(_config.RouteTallies, SaveConfig);
        var tries = new TryCounter(tally, log);
        var posture = new Posture(objects, condition, data, log);
        _navigator = new Navigator(framework, clientState, objects, condition, chat, log, vnav, lifestream,
            aetherytes, progress, positions, _config, _report, walkable, runner, _routes, tries, new MappingTheRealmIpc(pi, log),
            new RouteResumer(objects, condition, log, vnavPath), new ZonePlacer(objects, condition, log, vnav), posture);
        _markers.Target = () => _navigator.IsActive ? _navigator.Target?.Index : null;
        _tour = new TourRunner(framework, _navigator, progress, simulation, _report, chat);
        _autoTour = new AutoTour(framework, clientState, playerState, objects, condition, chat, log, _navigator, progress, _catalog,
            _routes, aetherytes, positions, _config, SaveConfig, _report, _notifier.TellInWindows, posture);
        _screen = new ScreenAwake(framework, log, () => _config.KeepScreenOn && (_tour.IsRunning || _autoTour.IsRunning));
        // After the tours: whatever happens here, they get the result of the trip first.
        _checks = new CheckRecorder(_navigator, _catalog, _routes, positions, log, _report, _config.Checks, SaveConfig,
            () => HostBusy() is not null || _bench!.IsRunning, RouteAuthor);
        _dryRun = new DryRun(_catalog, progress, aetherytes, positions, walkable, vnav, clientState, _report, _routes);
        _recording = new RouteRecording(framework, objects, condition, clientState, chat, log, _routes.Store, RouteAuthor, _routes.GoalOf);
        _overlay = new RouteOverlay(gameGui, clientState, objects, _routes.GoalOf);
        _recording.Saved += message => _report.Add(ReportLevel.Info, "Recorder", message, DateTimeOffset.Now);
        // The bench has its own runner: a trip never shares one with it, and a trip stops it first.
        _bench = new RouteBench(framework, objects, condition, clientState, chat, log,
            new RouteRunner(objects, condition, log, vnavPath, _frameLimits), _overlay, HostBusy, tries);
        _bench.Ended += (message, failed) => _report.Add(failed ? ReportLevel.Warning : ReportLevel.Info, "Replay", message, DateTimeOffset.Now);
        _navigator.TripStarting += _bench.Stop;
        _resumeCheck = new ResumeCheck(framework, clientState, chat, log, new RouteResumer(objects, condition, log, vnavPath),
            () => HostBusy() ?? (_bench.IsRunning ? "a route replay is running" : null));
        _navigator.TripStarting += _resumeCheck.Stop;
        _editor = new RouteEditorWindow(_routes.Store, _overlay, _bench, objects, clientState, log,
            () => _recording.IsRecording || _navigator.IsActive || _tour.IsRunning || _autoTour.IsRunning, RouteAuthor, _routes.GoalOf);

        var lastIsAuto = false;
        _tour.Started += () => lastIsAuto = false;
        _autoTour.Started += () => lastIsAuto = true;
        _reportWindow = new ReportWindow(_report, () => lastIsAuto ? _autoTour.Session?.Results ?? [] : _tour.LastResults,
            () => Header(data, clientState), _checks);
        _pluginsWindow = new PluginsWindow(pi, clientState, new PluginInstaller(log));
        var alertsWindow = new AlertsWindow(_config, SaveConfig, _notifier, _pluginsWindow);
        var puzzles = new VistaPuzzles(_catalog, _routes, progress, () => HostBusy() is not null || _bench.IsRunning);
        _puzzlesWindow = new PuzzlesWindow(_config, puzzles, tally, _navigator, _tour, progress, PuzzlesBusy, EditRoute);
        _tour.PuzzleRunEnded += summary =>
        {
            _config.LastPuzzleRun = summary;
            _config.LastPuzzleRunAt = DateTimeOffset.Now;
            SaveConfig();
            _log.Info($"jump puzzles run: {summary}");
        };
        _tourWindow = new TourWindow(_config, SaveConfig, _autoTour, _catalog, progress, _navigator, _checks, () => _mainWindow!.ShownToDo(), PuzzlesBusy);
        _mainWindow = new MainWindow(_config, SaveConfig, PrintDataCheck, _catalog, progress, availability, _markers, _navigator,
            positions, clientState, objects, gameGui, simulation, _tour, _autoTour, _tourWindow, PuzzlesBusy, _dryRun, _report, _reportWindow, EditRoute,
            vista => _routes.Store.Get(VistaRoutes.NameOf(vista), vista.TerritoryId), _pluginsWindow, alertsWindow,
            _puzzlesWindow, puzzles, _recording, Record);
        _windows.AddWindow(_mainWindow);
        _windows.AddWindow(_reportWindow);
        _windows.AddWindow(_pluginsWindow);
        _windows.AddWindow(_puzzlesWindow);
        _windows.AddWindow(_tourWindow);
        _windows.AddWindow(alertsWindow);
        _windows.AddWindow(_editor);

        _pi.UiBuilder.Draw += _overlay.Draw;
        _pi.UiBuilder.Draw += _windows.Draw;
        _pi.UiBuilder.OpenMainUi += _mainWindow.Toggle;
        // Settings live in the main window's Options menu (Dalamud warns when no config callback is registered).
        _pi.UiBuilder.OpenConfigUi += _mainWindow.Toggle;

        var info = new CommandInfo(OnCommand) { HelpMessage = "Open the sightseeing log window. \"check\" reports game data anomalies, \"report\" opens the report window, \"plugins\" lists the plugins it works with, \"tour\" opens the automatic tour, \"puzzles\" opens the jump puzzles, \"record <vista>\" and \"record stop\" record a jump puzzle, \"route <vista>\" shows its route on screen (again to hide it), \"route off\" hides it, \"route edit <vista>\" opens the route editor, \"route check <vista>\" tells from which point its jump puzzle would go on after a fall where you stand, \"route stop\" stops a replay started from the editor." };
        _commands.AddHandler(Command, info);
        _commands.AddHandler(CommandAlias, new CommandInfo(OnCommand) { ShowInHelp = false });
    }

    public void Dispose()
    {
        _commands.RemoveHandler(Command);
        _commands.RemoveHandler(CommandAlias);
        _pi.UiBuilder.OpenMainUi -= _mainWindow.Toggle;
        _pi.UiBuilder.OpenConfigUi -= _mainWindow.Toggle;
        _pi.UiBuilder.Draw -= _windows.Draw;
        _pi.UiBuilder.Draw -= _overlay.Draw;
        _windows.RemoveAllWindows();

        _navigator.TripStarting -= _bench.Stop;
        _navigator.TripStarting -= _resumeCheck.Stop;
        _resumeCheck.Dispose();
        _bench.Dispose();
        _recording.Dispose();
        _checks.Dispose();
        _screen.Dispose();
        _autoTour.Dispose();
        _tour.Dispose();
        _navigator.Dispose();
        _frameLimits.Restore();
        _unlockHook.Dispose();
        _notifier.Dispose();
        _markers.Dispose();
        _vfx.Dispose();
        SaveConfig();
    }

    private static PluginConfig LoadConfig(IDalamudPluginInterface pi, IPluginLog log, out string? problem, out bool keepFile)
    {
        problem = null;
        keepFile = false;
        try
        {
            return pi.GetPluginConfig() as PluginConfig ?? new PluginConfig();
        }
        catch (Exception e)
        {
            keepFile = !FileAside.Copy(pi.ConfigFile.FullName, DateTime.Now, out var copy);
            problem = "Your settings could not be read, the default ones are used. "
                      + (keepFile ? "The file is left as it is: changes made now are not kept. Restart the plugin to try again."
                          : copy is null ? "There was no file to keep."
                          : $"The old file is kept as {Path.GetFileName(copy)}.");
            log.Error(e, problem);
            return new PluginConfig();
        }
    }

    private void SaveConfig()
    {
        if (!_keepConfigFile)
        {
            _pi.SavePluginConfig(_config);
        }
    }

    /// <summary>A problem met at startup: in the report window and in the chat.</summary>
    private void Warn(string source, string message)
    {
        _report.Add(ReportLevel.Error, source, message, DateTimeOffset.Now);
        _chat.PrintError(message, "TouristAuto");
    }

    private void OnCommand(string command, string arguments)
    {
        if (arguments.Trim().Equals("check", StringComparison.OrdinalIgnoreCase))
        {
            PrintDataCheck();
            return;
        }

        if (arguments.Trim().Equals("report", StringComparison.OrdinalIgnoreCase))
        {
            _reportWindow.Show();
            return;
        }

        if (arguments.Trim().Equals("plugins", StringComparison.OrdinalIgnoreCase))
        {
            _pluginsWindow.Show();
            return;
        }

        if (arguments.Trim().Equals("tour", StringComparison.OrdinalIgnoreCase))
        {
            _tourWindow.Show();
            return;
        }

        if (arguments.Trim().Equals("puzzles", StringComparison.OrdinalIgnoreCase))
        {
            _puzzlesWindow.Show();
            return;
        }

        var words = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length > 0 && words[0].Equals("record", StringComparison.OrdinalIgnoreCase))
        {
            Record(words.Length > 1 ? words[1] : null);
            return;
        }

        if (words.Length > 0 && words[0].Equals("route", StringComparison.OrdinalIgnoreCase))
        {
            if (words.Length > 1 && words[1].Equals("edit", StringComparison.OrdinalIgnoreCase))
            {
                if (FindVista(words.Length > 2 ? words[2] : null) is { } vista)
                {
                    EditRoute(vista);
                }
                else
                {
                    _chat.PrintError("Usage: /tauto route edit <vista number>.", "TouristAuto");
                }

                return;
            }

            if (words.Length > 1 && words[1].Equals("check", StringComparison.OrdinalIgnoreCase))
            {
                CheckRoute(words.Length > 2 ? words[2] : null);
                return;
            }

            if (words.Length > 1 && words[1].Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                if (_bench.IsRunning)
                {
                    _bench.Stop();
                }
                else
                {
                    _chat.PrintError("No route replay is running.", "TouristAuto");
                }

                return;
            }

            ShowRoute(words.Length > 1 ? words[1] : null);
            return;
        }

        _mainWindow.Toggle();
    }

    private void Record(string? argument)
    {
        if (argument is not null && argument.Equals("stop", StringComparison.OrdinalIgnoreCase))
        {
            var name = _recording.Name;
            var territory = _recording.Territory;
            _recording.Stop();
            if (name is not null && _overlay.Name == name && _routes.Store.Get(name, territory).Route is { } saved)
            {
                // The live drawing becomes the route as saved.
                _overlay.Show(name, territory, () => saved.Points);
            }

            _editor.Refresh();
            return;
        }

        if (_recording.IsRecording)
        {
            _chat.PrintError("Already recording: type /tauto record stop first.", "TouristAuto");
            return;
        }

        if ((HostBusy() ?? (_bench.IsRunning ? "a route replay is running" : null)) is { } busy)
        {
            _chat.PrintError($"Cannot record now: {busy}, it would be recorded too.", "TouristAuto");
            _log.Info($"recording refused: {busy}");
            return;
        }

        var number = argument?.TrimStart('#');
        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            || _catalog.Vistas.FirstOrDefault(v => v.Number == n) is not { } vista)
        {
            _chat.PrintError("Usage: /tauto record <vista number>, then /tauto record stop.", "TouristAuto");
            return;
        }

        if (_clientState.TerritoryType != vista.TerritoryId)
        {
            _chat.PrintError($"#{vista.Number:000} is in {vista.ZoneName}: go there, stand at the foot of the puzzle, then record.", "TouristAuto");
            _log.Info($"#{vista.Number:000}: recording refused, in zone {_clientState.TerritoryType} instead of {vista.TerritoryId} ({vista.ZoneName})");
            return;
        }

        _recording.Start(VistaRoutes.NameOf(vista), vista.TerritoryId, $"#{vista.Number:000} {vista.Name}", $"#{vista.Number:000}");
        if (_recording.IsRecording)
        {
            _overlay.Show(VistaRoutes.NameOf(vista), vista.TerritoryId, () => _recording.Points);
        }
    }

    /// <summary>"/tauto route &lt;vista&gt;": shows the vista's route on screen, or hides it when shown; "off" hides it.</summary>
    private void ShowRoute(string? argument)
    {
        if (argument is not null && argument.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            _log.Info($"route drawing hidden ({_overlay.Name ?? "none shown"})");
            _overlay.Hide();
            return;
        }

        var number = argument?.TrimStart('#');
        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            || _catalog.Vistas.FirstOrDefault(v => v.Number == n) is not { } vista)
        {
            _chat.PrintError("Usage: /tauto route <vista number> (again to hide it), /tauto route off.", "TouristAuto");
            return;
        }

        var name = VistaRoutes.NameOf(vista);
        if (_overlay.Name == name && !_recording.IsRecording)
        {
            _overlay.Hide();
            _log.Info($"#{vista.Number:000}: route drawing hidden");
            return;
        }

        if (_routes.Resolve(vista, out var source).JumpPuzzle?.Route is not { } route)
        {
            _chat.PrintError($"#{vista.Number:000} has no recorded route.", "TouristAuto");
            return;
        }

        _overlay.Show(name, vista.TerritoryId, () => route);
        _log.Info($"#{vista.Number:000}: route drawn ({(source == RouteSource.Local ? "local" : "built-in")}, {route.Count} points)");
        var where = _clientState.TerritoryType == vista.TerritoryId ? string.Empty : $" It shows once in {vista.ZoneName}.";
        _chat.Print($"Route of #{vista.Number:000} shown ({(source == RouteSource.Local ? "local" : "built-in")}, {route.Count} points).{where}", "TouristAuto");
    }

    /// <summary>"/tauto route check &lt;vista&gt;": from which point its jump puzzle would go on after a fall right here.</summary>
    private void CheckRoute(string? argument)
    {
        if (FindVista(argument) is not { } vista)
        {
            _chat.PrintError("Usage: /tauto route check <vista number>.", "TouristAuto");
            return;
        }

        if (_routes.Resolve(vista, out _).JumpPuzzle?.Route is not { } route)
        {
            _chat.PrintError($"#{vista.Number:000} has no recorded route.", "TouristAuto");
            return;
        }

        _resumeCheck.Run(route, vista.TerritoryId, $"#{vista.Number:000}");
    }

    /// <summary>The name that signs routes (Options > Routes), or null when none is set.</summary>
    private string? RouteAuthor() => string.IsNullOrWhiteSpace(_config.RouteAuthor) ? null : _config.RouteAuthor.Trim();

    /// <summary>Why a route replay from the editor cannot start now, or null.</summary>
    private string? HostBusy() =>
        _navigator.IsActive ? "a trip is running"
        : _tour.IsRunning || _autoTour.IsRunning ? "a tour is running"
        : _recording.IsRecording ? "a route is being recorded"
        : null;

    /// <summary>Why the "Jump puzzles" and "Tour" windows cannot start a trip now, or null.</summary>
    private string? PuzzlesBusy() =>
        HostBusy()
        ?? (_bench.IsRunning ? "a route replay is running"
            : _pluginsWindow.BlocksTravel ? "a required plugin is missing"
            : null);

    private Vista? FindVista(string? argument)
    {
        var number = argument?.TrimStart('#');
        return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? _catalog.Vistas.FirstOrDefault(v => v.Number == n)
            : null;
    }

    private void EditRoute(Vista vista)
    {
        _editor.Open(VistaRoutes.NameOf(vista), vista.TerritoryId, $"#{vista.Number:000} {vista.Name}");
        _log.Info($"#{vista.Number:000}: route editor opened");
    }

    private static ReportHeader Header(IDataManager data, IClientState clientState)
    {
        var zone = data.GetExcelSheet<TerritoryType>().GetRowOrDefault(clientState.TerritoryType)?.PlaceName.ValueNullable?.Name.ExtractText();
        return new ReportHeader(
            typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "?",
            typeof(IDalamudPluginInterface).Assembly.GetName().Version?.ToString() ?? "?",
            data.GameData.Repositories.TryGetValue("ffxiv", out var repo) ? repo.Version : "?",
            string.IsNullOrEmpty(zone) ? $"territory {clientState.TerritoryType}" : zone,
            DateTimeOffset.UtcNow);
    }

    private void PrintDataCheck()
    {
        _chat.Print($"{_catalog.Vistas.Count} vistas loaded ({_catalog.Vistas.Count(v => !v.Conditions.IsUnconditional)} with time/weather, {_catalog.Vistas.Count(v => v.CorrectedPosition is not null)} corrected positions).", "TouristAuto");
        foreach (var gate in _catalog.Gates.QuestGates)
        {
            _chat.Print($"#{gate.First + 1:000}-#{gate.Last + 1:000}: quest {gate.QuestId} \"{gate.QuestName}\"", "TouristAuto");
        }

        var state = $"State of the sightseeing log in the game: {PlayerProgress.LogState()} (2 once #021-#080 are open).";
        _chat.Print(state, "TouristAuto");
        _log.Info(state);

        if (_catalog.Anomalies.Count == 0)
        {
            _chat.Print("No data anomaly found.", "TouristAuto");
            return;
        }

        foreach (var anomaly in _catalog.Anomalies)
        {
            _chat.PrintError(anomaly, "TouristAuto");
        }
    }
}
