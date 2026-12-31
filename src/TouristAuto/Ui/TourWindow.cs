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
using TouristAuto.Config;
using TouristAuto.Domain;
using TouristAuto.Game;
using TouristAuto.Routes;

namespace TouristAuto.Ui;

/// <summary>Starts the automatic tour, and tells what it does, what comes next and what it gave up on.</summary>
public sealed class TourWindow : ShowableWindow
{
    private static readonly (int Minutes, string Name)[] Waits = [(10, "10 min"), (30, "30 min"), (120, "2 h"), (0, "never stop")];

    private readonly PluginConfig _config;
    private readonly Action _saveConfig;
    private readonly AutoTour _tour;
    private readonly VistaCatalog _catalog;
    private readonly PlayerProgress _progress;
    private readonly Navigator _navigator;
    private readonly CheckRecorder _checks;
    private readonly Func<IReadOnlyList<Vista>> _shown;
    private readonly Func<string?> _busy;
    private Scope _scope = Scope.Remaining;

    /// <param name="shown">The vistas to do in the list of the main window.</param>
    /// <param name="busy">Why no trip can start now ("a trip is running"), or null.</param>
    public TourWindow(PluginConfig config, Action saveConfig, AutoTour tour, VistaCatalog catalog, PlayerProgress progress,
        Navigator navigator, CheckRecorder checks, Func<IReadOnlyList<Vista>> shown, Func<string?> busy)
        : base("Tour###TouristAutoTour")
    {
        _config = config;
        _saveConfig = saveConfig;
        _tour = tour;
        _catalog = catalog;
        _progress = progress;
        _navigator = navigator;
        _checks = checks;
        _shown = shown;
        _busy = busy;
        Size = new Vector2(520, 340);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private enum Scope
    {
        Remaining,
        Shown,
        Simulated,
        Unchecked,
        ToFix,
    }

    public override void Draw()
    {
        if (!_progress.IsLoggedIn)
        {
            ImGui.TextUnformatted("Log in to start a tour.");
            return;
        }

        if (_tour.IsRunning)
        {
            DrawRunning();
        }
        else
        {
            DrawStart();
        }

        DrawResults();
    }

    private void DrawStart()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Vistas");
        ImGui.SameLine();
        if (ImGui.RadioButton("all remaining", _scope == Scope.Remaining))
        {
            _scope = Scope.Remaining;
        }

        ImGui.SameLine();
        if (ImGui.RadioButton("shown in the list", _scope == Scope.Shown))
        {
            _scope = Scope.Shown;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("The vistas of the main window that are not done, with its options (Options > Visibility).");
        }

        var simulated = _catalog.Vistas.Where(v => _progress.IsSimulated(v) && _tour.IsToDo(v)).ToList();
        if (simulated.Count == 0 && _scope == Scope.Simulated)
        {
            _scope = Scope.Remaining;
        }

        if (simulated.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton("simulated (test)", _scope == Scope.Simulated))
            {
                _scope = Scope.Simulated;
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Only the vistas ticked Simulate. To try the waits too: Test > Simulated vistas follow time and weather.");
            }
        }

        var uncheckedYet = WithState(CheckState.Unknown);
        var toFix = WithState(CheckState.ToFix);
        DrawCheckScopes(uncheckedYet, toFix);
        var check = _scope is Scope.Unchecked or Scope.ToFix;

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Stop if nothing opens within");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110 * ImGuiHelpers.GlobalScale);
        var current = Waits.Where(w => w.Minutes == _config.TourWaitMinutes).Select(w => w.Name).FirstOrDefault() ?? $"{_config.TourWaitMinutes} min";
        using (var combo = ImRaii.Combo("##wait", current))
        {
            if (combo)
            {
                foreach (var (minutes, name) in Waits)
                {
                    if (ImGui.Selectable(name, minutes == _config.TourWaitMinutes))
                    {
                        _config.TourWaitMinutes = minutes;
                        _saveConfig();
                    }
                }
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Some vistas open a few minutes a day. The tour can go on later from where it stopped.");
        }

        var keepScreenOn = _config.KeepScreenOn;
        if (ImGui.Checkbox("Keep the screen on during a tour", ref keepScreenOn))
        {
            _config.KeepScreenOn = keepScreenOn;
            _saveConfig();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("With the screen off the game may run at 20 fps: jumps fail, and landings are less precise.\n"
                             + "Do not turn the screen off or lock the PC yourself either.");
        }

        var (todo, label) = _scope switch
        {
            Scope.Shown => (_shown(), "vistas shown"),
            Scope.Simulated => (simulated, "simulated"),
            Scope.Unchecked => (uncheckedYet, "not checked yet"),
            Scope.ToFix => (toFix, "to fix"),
            _ => (_catalog.Vistas.Where(_tour.IsToDo).ToList(), "all remaining"),
        };
        if (check)
        {
            ImGui.TextWrapped($"{todo.Count} to replay whatever their time and weather, about {DurationFormat.Rough(_tour.TimeFor(todo.Count))}. "
                              + "Stop when you want and start again later: what is checked is kept.");
        }
        else
        {
            var timed = todo.Count(v => !v.Conditions.IsUnconditional);
            ImGui.TextUnformatted($"{todo.Count} to do, {timed} of them with a time or weather.");
        }

        var busy = _busy();
        using (ImRaii.Disabled(busy is not null || todo.Count == 0))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Route, "Start tour"))
            {
                _tour.Start(todo, label, check);
            }
        }

        BusyTooltip(busy, "Does them one after the other and waits for their time and weather. A fight is waited out, not fought.");

        var left = _tour.Resumable();
        if (left.Count == 0)
        {
            return;
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(busy is not null))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Play, $"Resume tour ({left.Count} left)"))
            {
                _tour.Resume();
            }
        }

        BusyTooltip(busy, "Goes on with what was left of the last tour.");
    }

    /// <summary>What this character can replay: a vista it has not logged would be a real attempt.</summary>
    private List<Vista> WithState(CheckState state)
    {
        var statuses = _checks.Statuses;
        return _catalog.Vistas.Where(v => statuses[v.Number].State == state && _progress.IsLoggedByGame(v)).ToList();
    }

    private int LeftOut()
    {
        var statuses = _checks.Statuses;
        return _catalog.Vistas.Count(v => statuses[v.Number].State == CheckState.Unknown && !_progress.IsLoggedByGame(v));
    }

    /// <summary>Test choices, only shown when they have something to do.</summary>
    private void DrawCheckScopes(List<Vista> uncheckedYet, List<Vista> toFix)
    {
        if ((_scope == Scope.Unchecked && uncheckedYet.Count == 0) || (_scope == Scope.ToFix && toFix.Count == 0))
        {
            _scope = Scope.Remaining;
        }

        if (uncheckedYet.Count == 0 && toFix.Count == 0)
        {
            return;
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Test");
        if (uncheckedYet.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"not checked yet ({uncheckedYet.Count})", _scope == Scope.Unchecked))
            {
                _scope = Scope.Unchecked;
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Replays vistas you already logged, to check that the plugin can do them. The most doubtful ones first.\n"
                                 + $"{LeftOut()} left out because this character has not logged them. Results: Report window, Checks.");
            }
        }

        if (toFix.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"to fix ({toFix.Count})", _scope == Scope.ToFix))
            {
                _scope = Scope.ToFix;
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Tries again those whose last replay failed. The reasons are in the Report window, Checks.");
            }
        }
    }

    private static void BusyTooltip(string? busy, string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(busy is null ? text : $"Not now: {busy}.");
        }
    }

    private void DrawRunning()
    {
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Stop, "Stop"))
        {
            _tour.Stop();
            return;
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
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"{_tour.Label}: {_tour.Session?.Done} done, {_tour.Session?.Remaining.Count} left");

        using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudOrange))
        {
            var countdown = _tour.WaitingFor is { } waiting
                ? $" (leaving in {DurationFormat.Compact(waiting.LeaveAt - DateTimeOffset.UtcNow)})"
                : string.Empty;
            ImGui.TextWrapped($"Now: {_tour.Status}{countdown}");
            if (_navigator is { IsActive: true, Status: { } trip })
            {
                ImGui.TextWrapped(trip);
            }
        }

        if (_tour.Next is { } next)
        {
            var vista = _tour.VistaOf(next.Vista);
            var opens = next.Window is { } window && window.Start > DateTimeOffset.UtcNow
                ? $", opens at {window.Start.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)}"
                : string.Empty;
            ImGui.TextWrapped($"Next: #{vista.Number:000} {vista.Name} ({vista.ZoneName}{opens})");
        }
    }

    private void DrawResults()
    {
        if (_tour.Session is not { } session)
        {
            return;
        }

        ImGui.Separator();
        if (!_tour.IsRunning && _tour.LastEnd is { } end)
        {
            ImGui.TextWrapped($"Last tour {end}");
            ImGui.TextWrapped(session.Summary());
        }

        if (session.GaveUp.Count == 0)
        {
            return;
        }

        ImGui.TextUnformatted($"Given up ({session.GaveUp.Count}):");
        foreach (var result in session.GaveUp)
        {
            ImGui.TextWrapped($"#{result.Number:000} {result.Name}: {result.Reason ?? result.Outcome.ToString()}");
        }
    }
}
