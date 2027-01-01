using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using TouristAuto.Config;
using TouristAuto.Domain;
using TouristAuto.Game;
using TouristAuto.Routes;

namespace TouristAuto.Ui;

public sealed class MainWindow : Window
{
    private readonly PluginConfig _config;
    private readonly Action _saveConfig;
    private readonly Action _printDataCheck;
    private readonly VistaCatalog _catalog;
    private readonly PlayerProgress _progress;
    private readonly AvailabilityCache _availability;
    private readonly MarkerService _markers;
    private readonly Navigator _navigator;
    private readonly UserPositions _positions;
    private readonly IClientState _clientState;
    private readonly IObjectTable _objects;
    private readonly IGameGui _gameGui;
    private readonly SimulationSet _simulation;
    private readonly TourRunner _tour;
    private readonly AutoTour _autoTour;
    private readonly TourWindow _tourWindow;
    private readonly Func<string?> _busy;
    private readonly DryRun _dryRun;
    private readonly ReportLog _report;
    private readonly ReportWindow _reportWindow;
    private readonly PluginsWindow _pluginsWindow;
    private readonly AlertsWindow _alertsWindow;
    private readonly PuzzlesWindow _puzzlesWindow;
    private readonly VistaPuzzles _puzzles;
    private readonly Action<Vista> _editRoute;
    private readonly RouteRecording _recording;
    private readonly Action<string> _record;
    private readonly Func<Vista, RouteLookup> _routeOf;
    private readonly Dictionary<int, (DateTime At, RouteLookup Lookup)> _routeCache = [];

    public MainWindow(
        PluginConfig config,
        Action saveConfig,
        Action printDataCheck,
        VistaCatalog catalog,
        PlayerProgress progress,
        AvailabilityCache availability,
        MarkerService markers,
        Navigator navigator,
        UserPositions positions,
        IClientState clientState,
        IObjectTable objects,
        IGameGui gameGui,
        SimulationSet simulation,
        TourRunner tour,
        AutoTour autoTour,
        TourWindow tourWindow,
        Func<string?> busy,
        DryRun dryRun,
        ReportLog report,
        ReportWindow reportWindow,
        Action<Vista> editRoute,
        Func<Vista, RouteLookup> routeOf,
        PluginsWindow pluginsWindow,
        AlertsWindow alertsWindow,
        PuzzlesWindow puzzlesWindow,
        VistaPuzzles puzzles,
        RouteRecording recording,
        Action<string> record)
        : base(VersionLabel.MainWindowTitle(typeof(MainWindow).Assembly.GetName().Version), ImGuiWindowFlags.MenuBar)
    {
        _editRoute = editRoute;
        _recording = recording;
        _record = record;
        _routeOf = routeOf;
        _pluginsWindow = pluginsWindow;
        _alertsWindow = alertsWindow;
        _puzzlesWindow = puzzlesWindow;
        _puzzles = puzzles;
        _simulation = simulation;
        _tour = tour;
        _autoTour = autoTour;
        _tourWindow = tourWindow;
        _busy = busy;
        _dryRun = dryRun;
        _report = report;
        _reportWindow = reportWindow;
        _positions = positions;
        _config = config;
        _saveConfig = saveConfig;
        _printDataCheck = printDataCheck;
        _catalog = catalog;
        _progress = progress;
        _availability = availability;
        _markers = markers;
        _navigator = navigator;
        _clientState = clientState;
        _objects = objects;
        _gameGui = gameGui;

        Size = new Vector2(380, 480);
        SizeCondition = ImGuiCond.FirstUseEver;
        IsOpen = config.OpenOnStart;

        TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.Heart,
            IconOffset = new Vector2(2, 1),
            ShowTooltip = () => ImGui.SetTooltip("Support TouristAuto on Ko-fi"),
            Click = _ => Util.OpenLink(SupportLink.Url),
        });
    }

    private sealed record Row(Vista Vista, bool Complete, bool Unlocked, bool Available, AvailabilityWindow? Window, float? Distance);

    public override void Draw()
    {
        DrawMenuBar();

        if (!_progress.IsLoggedIn)
        {
            ImGui.TextUnformatted("Log in to see your sightseeing log.");
            return;
        }

        if (_pluginsWindow.BlocksTravel)
        {
            ImGui.TextColored(ImGuiColors.DalamudRed, "A required plugin is missing: trips or jump puzzles will fail.");
            ImGui.SameLine();
            if (ImGui.SmallButton("Show plugins"))
            {
                _pluginsWindow.Show();
            }

            ImGui.Separator();
        }

        DrawRecordingBar();
        var rows = BuildRows();
        DrawSimulationBanner();
        DrawTourBar(rows);

        if (_navigator.IsActive)
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Stop))
            {
                _navigator.Stop();
            }

            if (_navigator.IsPaused)
            {
                ImGui.SameLine();
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Play, "Continue"))
                {
                    _navigator.Continue();
                }
            }

            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudOrange))
            {
                ImGui.TextWrapped(_navigator.Status ?? "Travelling...");
            }

            ImGui.Separator();
        }

        var closest = rows
            .Where(r => r.Available && !r.Complete && r.Unlocked && r.Distance.HasValue)
            .MinBy(r => r.Distance)?.Vista.Index;

        if (_config.SortMode == SortMode.Zone)
        {
            foreach (var group in rows.GroupBy(r => r.Vista.MapId))
            {
                var first = group.First().Vista;
                if (!ImGui.CollapsingHeader($"{first.ZoneName}##zone-{group.Key}"))
                {
                    continue;
                }

                using var indent = ImRaii.PushIndent();
                foreach (var row in group)
                {
                    DrawVista(row, closest);
                }
            }
        }
        else
        {
            foreach (var row in rows)
            {
                DrawVista(row, closest);
            }
        }
    }

    private List<Row> BuildRows()
    {
        var now = DateTimeOffset.UtcNow;
        var territory = _clientState.TerritoryType;
        var player = _objects.LocalPlayer?.Position;
        var rows = new List<Row>();

        foreach (var vista in _catalog.Vistas)
        {
            if (_config.OnlyShowCurrentZone && vista.TerritoryId != territory)
            {
                continue;
            }

            var complete = _progress.IsComplete(vista);
            var unlocked = _progress.IsUnlocked(vista);
            var available = vista.Conditions.IsAvailableAt(now);

            if ((complete && !_config.ShowFinished)
                || (!unlocked && !_config.ShowLocked)
                || (!complete && unlocked && !available && !_config.ShowUnavailable))
            {
                continue;
            }

            float? distance = player is { } p && vista.TerritoryId == territory
                ? Vector3.Distance(p, _positions.TargetFor(vista))
                : null;

            rows.Add(new Row(vista, complete, unlocked, available, _availability.Get(vista.Index, vista.Conditions, now), distance));
        }

        return _config.SortMode == SortMode.Zone
            ? rows.OrderBy(r => r.Vista.MapId).ThenBy(r => r.Vista.Index).ToList()
            : rows;
    }

    private void DrawSimulationBanner()
    {
        if (_simulation.Count == 0)
        {
            return;
        }

        using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudOrange))
        {
            ImGui.TextUnformatted($"Simulation: {_simulation.Count} vistas count as not done.");
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("Clear##simulation"))
        {
            _simulation.Clear();
            _markers.RefreshNow();
        }

        ImGui.Separator();
    }

    /// <summary>The vistas a tour of the list would do.</summary>
    public IReadOnlyList<Vista> ShownToDo() => ToDo(BuildRows());

    private static List<Vista> ToDo(List<Row> rows) => rows.Where(r => !r.Complete && r.Unlocked).Select(r => r.Vista).ToList();

    private void DrawTourBar(List<Row> rows)
    {
        if (_tour.Current is { } queue)
        {
            ImGui.TextUnformatted($"Tour: {queue.Label} {queue.Done}/{queue.Total}");
            ImGui.SameLine();
            if (ImGui.SmallButton("Stop tour"))
            {
                _tour.Stop();
            }

            ImGui.Separator();
            return;
        }

        if (_autoTour is { IsRunning: true, Session: { } session })
        {
            if (ImGui.SmallButton("Stop tour"))
            {
                _autoTour.Stop();
            }

            ImGui.SameLine();
            if (ImGui.SmallButton("Details"))
            {
                _tourWindow.Show();
            }

            ImGui.SameLine();
            ImGui.TextWrapped($"Tour: {session.Done} done, {session.Remaining.Count} left. {_autoTour.Status}");
            ImGui.Separator();
            return;
        }

        var todo = ToDo(rows);
        var busy = _busy();
        using (ImRaii.Disabled(todo.Count == 0 || busy is not null))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Route, $"Do the {todo.Count} vistas shown"))
            {
                _autoTour.Start(todo, "vistas shown");
                _tourWindow.Show();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(busy is not null
                ? $"Not now: {busy}."
                : "Do every vista of the list that is not done and unlocked, waiting for their time and weather.\n"
                  + "The Tour window shows what comes next and has the settings.");
        }

        ImGui.Separator();
    }

    private void DrawVista(Row row, int? closest)
    {
        var vista = row.Vista;
        var now = DateTimeOffset.UtcNow;

        Vector4? colour = row.Complete ? ImGuiColors.DalamudGrey2
            : !row.Unlocked ? ImGuiColors.DalamudRed
            : row.Available ? (closest == vista.Index ? ImGuiColors.DalamudOrange : ImGuiColors.ParsedGreen)
            : null;

        DateTimeOffset? countdown = null;
        if (!row.Complete && row.Window is { } window)
        {
            if (row.Available && _config.ShowTimeLeft)
            {
                countdown = window.End;
            }
            else if (!row.Available && _config.ShowTimeUntilAvailable)
            {
                countdown = window.Start;
            }
        }

        var suffix = string.Empty;
        if (row.Distance is { } distance)
        {
            suffix += $" ({distance:0}y)";
        }

        if (countdown is { } c)
        {
            suffix += $" ({DurationFormat.Compact(c - now)})";
        }

        if (_puzzles.IsPuzzle(vista))
        {
            suffix += " [jump puzzle]";
        }

        using var id = ImRaii.PushId(vista.Index);
        bool open;
        using (ImRaii.PushColor(ImGuiCol.Text, colour.GetValueOrDefault(), colour.HasValue))
        {
            open = ImGui.CollapsingHeader($"#{vista.Number:000} - {vista.Name}{suffix}###vista-{vista.Index}");
        }

        if (!open)
        {
            return;
        }

        DrawButtons(vista);
        DrawDetails(row);
    }

    private void DrawButtons(Vista vista)
    {
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Map))
        {
            _gameGui.OpenMapWithMapLink(vista.TerritoryId, vista.MapId, _positions.TargetFor(vista));
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Show the vista on the map");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(_recording.IsRecording))
        {
            if (ImGuiComponents.IconButton(FontAwesomeIcon.MapPin))
            {
                _navigator.Go(vista);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(_recording.IsRecording
                ? "A route is being recorded: stop it first, or the trip would be recorded too."
                : "Do this vista: MappingTheRealm does the trip, then the recorded route if there is one, and the emote.\n"
                             + "If that trip fails, a simpler one is tried from there.\n"
                             + "On a vista you already logged, this is a replay (the game does not log it twice).");
        }

        if (_progress.IsLoggedByGame(vista))
        {
            ImGui.SameLine();
            var simulated = _simulation.IsSimulated(vista.Index);
            using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudOrange, simulated))
            {
                if (ImGuiComponents.IconButton(FontAwesomeIcon.Flask))
                {
                    _simulation.Toggle(vista.Index);
                    _markers.RefreshNow();
                }
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(simulated
                    ? "Simulated: counts as not done. Click to stop simulating it."
                    : "Simulate: count as not done, to replay it in a test tour.");
            }
        }

        var player = _objects.LocalPlayer;
        if (player is not null && _clientState.TerritoryType == vista.TerritoryId)
        {
            ImGui.SameLine();
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Save))
            {
                Tell(vista, _positions.Set(vista, player.Position));
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Save my position here: travel will aim for this spot from now on.\n"
                                 + "Stand where the vista can be logged (on the ground), then click."
                                 + (vista.Zone is not { } zone ? string.Empty
                                     : zone.Problem(player.Position) is { } problem
                                         ? $"\n\nYou are outside the zone of the vista ({problem}): saved from here, the position\n"
                                           + "will only be used when no way to the vista is found."
                                         : "\n\nYou are in the zone of the vista."));
            }
        }

        if (_positions.Get(vista) is not null)
        {
            ImGui.SameLine();
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Undo))
            {
                Tell(vista, _positions.Clear(vista));
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Forget the saved position");
            }
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Stop))
        {
            _navigator.Stop();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Stop the trip (for when it gets stuck)");
        }
    }

    private void Tell(Vista vista, string? problem)
    {
        if (problem is not null)
        {
            _report.Add(ReportLevel.Error, "Positions", $"#{vista.Number:000}: not saved, {problem}", DateTimeOffset.Now);
            _reportWindow.Show();
        }
    }

    /// <summary>Always in sight while recording: the vista's own line may be closed or filtered out.</summary>
    private void DrawRecordingBar()
    {
        if (!_recording.IsRecording)
        {
            return;
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Stop, "Stop and save"))
        {
            _record("stop");
        }

        ImGui.SameLine();
        ImGui.TextColored(ImGuiColors.DalamudRed, $"Recording {_recording.Name}: {_recording.Points.Count} points, {_recording.Points.Count(p => p.Jump)} jumps");
        ImGui.Separator();
    }

    private void DrawRecordButton(Vista vista, bool hasRoute)
    {
        if (_recording.IsRecording && _recording.Name == VistaRoutes.NameOf(vista))
        {
            if (ImGui.SmallButton($"Stop and save##record{vista.Number}"))
            {
                _record("stop");
            }

            return;
        }

        var refusal = _busy() is { } busy ? $"Cannot record now: {busy}."
            : _clientState.TerritoryType != vista.TerritoryId ? $"Go to {vista.ZoneName} first."
            : null;
        using (ImRaii.Disabled(refusal is not null))
        {
            if (ImGui.SmallButton($"Record route##record{vista.Number}"))
            {
                _record(vista.Number.ToString(CultureInfo.InvariantCulture));
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(refusal ?? "Get off your mount and cancel Jog, click, go to the vista on foot, then click \"Stop and save\"."
                + (hasRoute ? "\nThe new route takes the place of the present one." : string.Empty));
        }
    }

    private void DrawDetails(Row row)
    {
        var vista = row.Vista;
        using var table = ImRaii.Table("details", 2);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn("Label", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Eorzea time").X + (ImGui.GetStyle().ItemSpacing.X * 2));
        ImGui.TableSetupColumn("Value");

        Line("Command", vista.EmoteCommand ?? "<unknown>");
        if (vista.TimeText is { } time)
        {
            Line("Eorzea time", time);
        }

        if (vista.WeatherText is { } weather)
        {
            Line("Weather", weather);
        }

        if (!row.Unlocked)
        {
            Line("Unlock", vista.Gate.Kind == GateKind.Quest
                ? $"Quest \"{vista.Gate.Quest!.QuestName}\""
                : "Log ARR vistas #1-20, then talk to Millith Ironheart (Old Gridania)");
        }

        if (vista.Comment is { } comment)
        {
            Line("Comment", comment);
        }

        var route = RouteOf(vista);
        if (vista.JumpPuzzle is not null || route.Source == RouteSource.Local)
        {
            var points = route.Route?.Points;
            Line(RouteNaming.Title(points, vista.JumpPuzzle?.After is not null), PuzzleText.Route(vista.Number, route.Source, points?.Count ?? 0, points?.Count(p => p.Jump) ?? 0,
                route.Route is { } found ? RouteCredit.Line(found) : null));
            if (vista.JumpPuzzle?.Guide is { } guide)
            {
                Line("Guide", guide);
            }
        }

        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(1);
        DrawRecordButton(vista, route.Source != RouteSource.None);
        if (vista.JumpPuzzle is not null || route.Source == RouteSource.Local)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton($"Edit route##edit{vista.Number}"))
            {
                _editRoute(vista);
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Open the route editor and draw the route on screen.");
            }
        }

        if (_positions.Get(vista) is { } saved)
        {
            Line("Position", $"saved by you ({saved.X:0.0}, {saved.Y:0.0}, {saved.Z:0.0})"
                             + (vista.Zone?.Problem(saved) is { } problem ? $", outside the zone ({problem}): approach only" : string.Empty));
        }
        else if (vista.CorrectedPosition is { } corrected)
        {
            Line("Position", vista.Zone?.Contains(corrected) == false ? "approach known (shipped data)" : "corrected (shipped data)");
        }

        if (!row.Complete && row.Window is { } window)
        {
            Line(row.Available ? "Next down" : "Next up", (row.Available ? window.End : window.Start).ToLocalTime().ToString("G"));
        }

        static void Line(string label, string value)
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            ImGui.TextUnformatted(label);
            ImGui.TableSetColumnIndex(1);
            ImGui.TextWrapped(value);
        }
    }

    /// <summary>The vista's route as the store finds it now, read again at most once a second (the window draws every frame).</summary>
    private RouteLookup RouteOf(Vista vista)
    {
        var now = DateTime.UtcNow;
        if (!_routeCache.TryGetValue(vista.Number, out var cached) || now - cached.At > TimeSpan.FromSeconds(1))
        {
            cached = (now, _routeOf(vista));
            _routeCache[vista.Number] = cached;
        }

        return cached.Lookup;
    }

    private void DrawMenuBar()
    {
        using var menuBar = ImRaii.MenuBar();
        if (!menuBar)
        {
            return;
        }

        using (var options = ImRaii.Menu("Options"))
        {
            if (options)
            {
                DrawOptions();
            }
        }

        if (ImGui.MenuItem("Plugins"))
        {
            _pluginsWindow.Show();
        }

        if (ImGui.MenuItem("Tour"))
        {
            _tourWindow.Show();
        }

        if (ImGui.MenuItem("Jump puzzles"))
        {
            _puzzlesWindow.Show();
        }

        using (var test = ImRaii.Menu("Test"))
        {
            if (test)
            {
                DrawTestMenu();
            }
        }

        using (var help = ImRaii.Menu("Help"))
        {
            if (help)
            {
                var warnings = _report.WarningCount;
                if (ImGui.MenuItem(warnings > 0 ? $"Report window ({warnings})" : "Report window"))
                {
                    _reportWindow.Show();
                }

                if (ImGui.MenuItem("Check game data"))
                {
                    _printDataCheck();
                }

                if (ImGui.MenuItem($"Copy my saved positions ({_positions.Count})", false, _positions.Count > 0))
                {
                    ImGui.SetClipboardText(_positions.Export());
                }

                using var unlock = ImRaii.Menu("Can't unlock vistas 21 to 80");
                if (unlock)
                {
                    using var wrap = ImRaii.TextWrapPos(ImGui.GetFontSize() * 12);
                    ImGui.TextUnformatted("Vistas 21 to 80 require the first 20. Talk to Millith Ironheart in Old Gridania to unlock the rest.");
                }
            }
        }
    }

    private void DrawTestMenu()
    {
        Toggle("Step by step", () => _config.StepMode, v => _config.StepMode = v);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Pause before every travel step until you press Continue.");
        }

        if (ImGui.MenuItem("Dry run (all vistas, without moving)"))
        {
            _reportWindow.ShowDryRun(_dryRun.Run());
        }

        var simulated = _catalog.Vistas.Where(v => _simulation.IsSimulated(v.Index)).ToList();
        if (ImGui.MenuItem($"Run test tour ({simulated.Count} simulated)", false, simulated.Count > 0 && _busy() is null))
        {
            _tour.Start(simulated, "test tour");
        }

        Toggle("Simulated vistas follow time and weather", () => _config.SimulatedFollowWindows, v => _config.SimulatedFollowWindows = v);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("To try the waits of a tour with vistas already logged. Read when the tour starts.");
        }

        if (ImGui.MenuItem("Clear simulation", false, _simulation.Count > 0))
        {
            _simulation.Clear();
            _markers.RefreshNow();
        }

        if (ImGui.MenuItem("Report window"))
        {
            _reportWindow.Show();
        }
    }

    private void DrawOptions()
    {
        using (var sort = ImRaii.Menu("Sort by"))
        {
            if (sort)
            {
                foreach (var mode in Enum.GetValues<SortMode>())
                {
                    if (ImGui.MenuItem($"{mode}", _config.SortMode == mode))
                    {
                        _config.SortMode = mode;
                        _saveConfig();
                    }
                }
            }
        }

        using (var times = ImRaii.Menu("Times"))
        {
            if (times)
            {
                Toggle("Show time until available", () => _config.ShowTimeUntilAvailable, v => _config.ShowTimeUntilAvailable = v);
                Toggle("Show time left", () => _config.ShowTimeLeft, v => _config.ShowTimeLeft = v);
            }
        }

        using (var visibility = ImRaii.Menu("Visibility"))
        {
            if (visibility)
            {
                Toggle("Show finished", () => _config.ShowFinished, v => _config.ShowFinished = v);
                Toggle("Show unavailable (time/weather)", () => _config.ShowUnavailable, v => _config.ShowUnavailable = v);
                Toggle("Show locked (not unlocked yet)", () => _config.ShowLocked, v => _config.ShowLocked = v);
                Toggle("Show current zone only", () => _config.OnlyShowCurrentZone, v => _config.OnlyShowCurrentZone = v);
                Toggle("Add markers for ARR vistas not logged yet", () => _config.ShowArrMarkers, v =>
                {
                    _config.ShowArrMarkers = v;
                    _markers.RefreshNow();
                });
            }
        }

        using (var routes = ImRaii.Menu("Routes"))
        {
            if (routes)
            {
                var author = _config.RouteAuthor;
                ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
                if (ImGui.InputTextWithHint("Route author", "your name", ref author, 40))
                {
                    _config.RouteAuthor = author;
                }

                if (ImGui.IsItemDeactivatedAfterEdit())
                {
                    _saveConfig();
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip("Signs the routes you record, edit or mark as checked (\"by Lumi, checked 21/12/2026\"), kept in\n"
                                     + "the route file and in \"Copy for vistas.jsonc\". Not your character name: routes may be shared.");
                }

                Toggle("Resume a jump puzzle after a fall (up to 3 times)", () => _config.ResumePuzzles, v => _config.ResumePuzzles = v);
                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip("Walks back to the farthest point of the route it can reach, or goes back to its start.\n"
                                     + "The fall still counts as a failed try. Not used by \"Replay from here\" in the editor.");
                }
            }
        }

        if (ImGui.MenuItem("Notifications..."))
        {
            _alertsWindow.Show();
        }

        Toggle("Open on start", () => _config.OpenOnStart, v => _config.OpenOnStart = v);
    }

    private void Toggle(string label, Func<bool> get, Action<bool> set)
    {
        var value = get();
        if (ImGui.MenuItem(label, ref value))
        {
            set(value);
            _saveConfig();
        }
    }
}
