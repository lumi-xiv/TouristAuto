using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;

namespace TouristAuto.Routes;

/// <summary>
/// Edits a route point by point, the route drawn on screen as it changes: move a point to where the player stands,
/// insert one after it, delete it, tick its jump, standing, sprint and run-up marks (kept coherent by <see cref="RouteEdit"/>),
/// replay from it (<see cref="RouteBench"/>). Changes stay in memory until "Save", which writes the local file (the
/// previous one kept as .bak). Every change can be undone and redone (<see cref="RouteHistory"/>, Ctrl+Z, Ctrl+Y),
/// Save, Discard and Back to built-in included. No editing while a route is recorded, a trip runs or a replay runs.
/// The window cannot be closed with unsaved changes.
/// </summary>
public sealed class RouteEditorWindow : ShowableWindow
{
    private const string UnsavedLine = "Unsaved changes: Save or Discard first.";

    /// <summary>Run-up given to a jump when "run-up" is ticked: vista 168, 21/12/2026, 0.12y at takeoff landed the
    /// jump, and the player runs about 0.06y more between the jump asked and the takeoff.</summary>
    private const float DefaultRunUp = 0.06f;

    private readonly RouteStore _store;
    private readonly RouteOverlay _overlay;
    private readonly RouteBench _bench;
    private readonly IObjectTable _objects;
    private readonly IClientState _clientState;
    private readonly IPluginLog _log;
    private readonly Func<bool> _busy;
    private readonly Func<string?> _author;
    private readonly Func<string, RouteGoal?> _goalOf;

    private readonly List<RoutePoint> _points = [];
    private string? _name;
    private uint _territory;
    private string _title = string.Empty;
    private readonly RouteHistory _history = new();
    private List<RoutePoint> _saved = [];
    private RouteLookup? _loaded;
    private int _selected;
    private bool _scrollToSelected;
    private string? _message;
    private bool _messageIsError;

    /// <param name="busy">True while the host does something the editor must not disturb (recording, trip).</param>
    /// <param name="author">Name to sign saved routes with ("Lumi"), or null when none is set.</param>
    /// <param name="goalOf">The place a route must reach, by route name.</param>
    public RouteEditorWindow(RouteStore store, RouteOverlay overlay, RouteBench bench, IObjectTable objects,
        IClientState clientState, IPluginLog log, Func<bool> busy, Func<string?> author,
        Func<string, RouteGoal?> goalOf)
        : base("Route editor###TouristAutoRouteEditor")
    {
        _store = store;
        _overlay = overlay;
        _bench = bench;
        _objects = objects;
        _clientState = clientState;
        _log = log;
        _busy = busy;
        _author = author;
        _goalOf = goalOf;
        Size = new Vector2(659, 483);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    /// <summary>The points differ from the route as loaded or saved (undoing back to it is no change).</summary>
    private bool Dirty => !_points.SequenceEqual(_saved);

    /// <param name="name">Route name ("vista-035").</param>
    /// <param name="title">How the route is called in the window ("#035 U'Ghamaro Mines").</param>
    public void Open(string name, uint territory, string title)
    {
        Show();
        if (Dirty)
        {
            // The same route keeps its changes; another one waits for Save or Discard.
            if (name != _name)
            {
                Say(UnsavedLine, error: true);
            }

            return;
        }

        _name = name;
        _territory = territory;
        _title = title;
        _message = null;
        _history.Clear();
        Load();
    }

    public override void PreDraw()
    {
        base.PreDraw();
        // Unsaved changes: no close button, no Escape. Closing would lose them.
        var dirty = Dirty;
        ShowCloseButton = !dirty;
        RespectCloseHotkey = !dirty;
        WindowName = $"Route editor: {_title}{(dirty ? " *" : string.Empty)}###TouristAutoRouteEditor";
    }

    public override void OnClose()
    {
        if (Dirty)
        {
            IsOpen = true;
            Say(UnsavedLine, error: true);
            return;
        }

        if (_overlay.Name == _name && !_bench.IsRunning)
        {
            _overlay.Hide();
        }
    }

    public override void Draw()
    {
        if (_name is not { } name)
        {
            ImGui.TextUnformatted("No route open.");
            return;
        }

        if (_overlay.Name == name)
        {
            _overlay.Selected = _points.Count > 0 ? _selected : null;
        }

        var locked = _busy() || _bench.IsRunning;
        if (!locked && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) && ImGui.GetIO().KeyCtrl)
        {
            if (ImGui.IsKeyPressed(ImGuiKey.Z) && !ImGui.GetIO().KeyShift)
            {
                Undo(name);
            }
            else if (ImGui.IsKeyPressed(ImGuiKey.Y) || (ImGui.IsKeyPressed(ImGuiKey.Z) && ImGui.GetIO().KeyShift))
            {
                Redo(name);
            }
        }

        DrawHeader(name, locked);
        if (_points.Count == 0)
        {
            ImGui.TextWrapped("No route under this name yet: record one first.");
            return;
        }

        var missing = RouteEdit.JumpsWithoutLanding(_points);
        DrawLandingWarning(missing);
        DrawTable(locked, missing);
        DrawSelected(name, locked);
    }

    /// <summary>A route may just have been recorded: shows it if it is the one open here. Unsaved changes stay (Save then refuses).</summary>
    public void Refresh()
    {
        if (IsOpen && _name is { } name && !Dirty && !_store.IsCurrent(name, _territory, _loaded!))
        {
            _history.Clear();
            Load();
            Say("New recording loaded.", error: false);
        }
    }

    /// <summary>Reads the route from the store. The undo history is kept: Save, Discard and Back to built-in can be undone.</summary>
    private void Load()
    {
        _loaded = _store.Get(_name!, _territory);
        _points.Clear();
        if (_loaded.Route is { } route)
        {
            _points.AddRange(route.Points);
        }

        _saved = _points.ToList();
        _selected = 0;
        _overlay.Show(_name!, _territory, () => _points);
    }

    private static string SourceText(RouteSource? source) => source switch
    {
        RouteSource.Local => "local",
        RouteSource.BuiltIn => "built-in",
        _ => "none",
    };

    private void DrawHeader(string name, bool locked)
    {
        var dirty = Dirty;
        ImGui.TextUnformatted($"Route {name}  ({SourceText(_loaded?.Source)}{(dirty ? ", edited *" : string.Empty)})");
        ImGui.SameLine();
        ImGui.TextDisabled($"{_points.Count} points, {_points.Count(p => p.Jump)} jumps");
        if (_loaded?.Route is { } loaded)
        {
            ImGui.TextDisabled(RouteCredit.History(loaded) is { } history
                ? $"{RouteCredit.Line(loaded)} ({history})"
                : RouteCredit.Line(loaded));
        }

        if (_loaded?.Error is { } error)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudRed))
            {
                ImGui.TextWrapped(error);
            }
        }

        using (ImRaii.Disabled(!dirty || locked))
        {
            if (ImGui.Button("Save"))
            {
                Save(name);
            }
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!dirty || locked))
        {
            if (ImGui.Button("Discard changes"))
            {
                _history.Record(_points, _selected);
                Load();
                Say("Changes discarded.", error: false);
                _log.Info($"{name}: editor changes discarded");
            }
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!_history.CanUndo || locked))
        {
            if (ImGui.Button("Undo"))
            {
                Undo(name);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip("Undo the last change (Ctrl+Z), Save, Discard and Back to built-in included.");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!_history.CanRedo || locked))
        {
            if (ImGui.Button("Redo"))
            {
                Redo(name);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip("Redo the change just undone (Ctrl+Y or Ctrl+Shift+Z).");
        }

        ImGui.SameLine();
        var hasBuiltIn = _store.HasBuiltIn(name);
        using (ImRaii.Disabled(_loaded?.Source != RouteSource.Local || !hasBuiltIn || locked))
        {
            if (ImGui.Button("Back to built-in"))
            {
                _history.Record(_points, _selected);
                var reverted = _store.RevertToBuiltIn(name);
                Load();
                _log.Info(reverted
                    ? $"{name}: local route set aside (.bak) from the editor, now built-in, {_points.Count} points"
                    : $"{name}: back to built-in refused (no local file or no built-in route)");
                Say(reverted
                    ? "Local file set aside (.bak): the built-in route is used again."
                    : "Nothing set aside: no local file, or no built-in route to go back to.", error: !reverted);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(hasBuiltIn
                ? "Set the local file aside (kept as .bak) and use the route shipped with the plugin."
                : "No built-in route: this would leave no route at all.");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(_points.Count == 0))
        {
            if (ImGui.Button("Copy for vistas.jsonc"))
            {
                // Unsaved changes: the check was made on another route, it is left out.
                var current = _loaded?.Route;
                var author = dirty ? RouteCredit.WithAuthor(current?.Author, _author()) : current?.Author;
                ImGui.SetClipboardText(RouteFile.ToVistasJsonc(_points, author, dirty ? null : current?.Checked));
                Say("Route copied: paste it in place of the \"author\", \"checked\" and \"route\" of this vista in vistas.jsonc.", error: false);
            }
        }

        ImGui.SameLine();
        var checker = _author();
        using (ImRaii.Disabled(dirty || locked || checker is null || _loaded?.Route is null))
        {
            if (ImGui.Button("Mark as checked"))
            {
                MarkChecked(name, checker!);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(checker is null
                ? "Set your name in Options > Routes first: the check is signed with it."
                : "The route as saved works (replayed to the end): sign and date the check. Any later change drops it.");
        }

        if (_message is { } message)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, _messageIsError ? ImGuiColors.DalamudRed : ImGuiColors.HealerGreen))
            {
                ImGui.TextWrapped(message);
            }
        }
    }

    private void DrawTable(bool locked, IReadOnlyList<int> missing)
    {
        var player = _objects.LocalPlayer?.Position;
        var inZone = _clientState.TerritoryType == _territory;
        var footer = ImGui.GetFrameHeightWithSpacing() * 3;
        using var table = ImRaii.Table("points", 8,
            ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingFixedFit,
            new Vector2(0, -footer));
        if (!table)
        {
            return;
        }

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("#");
        ImGui.TableSetupColumn("x");
        ImGui.TableSetupColumn("y");
        ImGui.TableSetupColumn("z");
        ImGui.TableSetupColumn("dist");
        ImGui.TableSetupColumn("Walk");
        ImGui.TableSetupColumn("Jump");
        ImGui.TableSetupColumn("Kind of jump");
        ImGui.TableHeadersRow();

        for (var i = 0; i < _points.Count; i++)
        {
            var point = _points[i];
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            ImGui.AlignTextToFramePadding(); // on the line of the checkboxes
            using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudRed, missing.Contains(i)))
            {
                if (ImGui.Selectable($"{i + 1}##row{i}", i == _selected,
                        ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap, Vector2.Zero))
                {
                    _selected = i;
                }
            }

            if (_scrollToSelected && i == _selected)
            {
                ImGui.SetScrollHereY(0.5f);
                _scrollToSelected = false;
            }

            ImGui.TableSetColumnIndex(1);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"{point.At.X:0.00}");
            ImGui.TableSetColumnIndex(2);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"{point.At.Y:0.00}");
            ImGui.TableSetColumnIndex(3);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"{point.At.Z:0.00}");
            ImGui.TableSetColumnIndex(4);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(player is { } at && inZone ? $"{Vector3.Distance(at, point.At):0.0}y" : "-");

            using (ImRaii.Disabled(locked))
            {
                ImGui.TableSetColumnIndex(5);
                var walk = point.Walk;
                if (ImGui.Checkbox($"##walk{i}", ref walk))
                {
                    var row = i;
                    Apply(() => RouteEdit.SetWalk(_points, row, walk) ? row : null);
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip("Walk from this point to the next one instead of running: off a ledge, you land much closer.");
                }

                ImGui.TableSetColumnIndex(6);
                var jump = point.Jump;
                if (ImGui.Checkbox($"##jump{i}", ref jump))
                {
                    var row = i;
                    Apply(() => RouteEdit.SetJump(_points, row, jump) ? row : null);
                }

                ImGui.TableSetColumnIndex(7);
                if (point.Jump)
                {
                    var standing = point.Standing;
                    if (ImGui.Checkbox($"standing##standing{i}", ref standing))
                    {
                        var row = i;
                        Apply(() => RouteEdit.SetStanding(_points, row, standing) ? row : null);
                    }

                    ImGui.SameLine();
                    var sprint = point.Sprint;
                    if (ImGui.Checkbox($"sprint##sprint{i}", ref sprint))
                    {
                        var row = i;
                        Apply(() => RouteEdit.SetSprint(_points, row, sprint) ? row : null);
                    }

                    ImGui.SameLine();
                    var hasRunUp = point.RunUp > 0;
                    if (ImGui.Checkbox($"run-up##runup{i}", ref hasRunUp))
                    {
                        var row = i;
                        var value = hasRunUp ? DefaultRunUp : 0f;
                        Apply(() => RouteEdit.SetRunUp(_points, row, value) ? row : null);
                    }

                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip("Short run-up: stop on this point, face the landing, run this many yalms, then "
                                         + "jump. Longer than a standing jump, shorter than a running one.");
                    }

                    if (point.RunUp > 0)
                    {
                        ImGui.SameLine();
                        ImGui.SetNextItemWidth(90 * ImGuiHelpers.GlobalScale);
                        var runUp = point.RunUp;
                        if (ImGui.InputFloat($"y##runupy{i}", ref runUp, 0.01f, 0.05f, "%.2f") && runUp > 0)
                        {
                            var row = i;
                            var value = MathF.Round(Math.Clamp(runUp, 0.01f, RouteEdit.MaxRunUp), 2);
                            Apply(() => RouteEdit.SetRunUp(_points, row, value) ? row : null);
                        }

                        if (ImGui.IsItemHovered())
                        {
                            ImGui.SetTooltip("Yalms run before the jump, from where the player stopped. Jump too short: "
                                             + "raise it; too long: lower it (0.01 by 0.01).");
                        }
                    }
                }
            }
        }
    }

    private void DrawSelected(string name, bool locked)
    {
        _selected = Math.Clamp(_selected, 0, _points.Count - 1);
        var player = _objects.LocalPlayer?.Position;
        var inZone = _clientState.TerritoryType == _territory && player is not null;

        ImGui.TextUnformatted($"Selected point {_selected + 1}:");
        ImGui.SameLine();
        using (ImRaii.Disabled(locked || !inZone))
        {
            if (ImGui.Button("Move here"))
            {
                var at = player!.Value;
                var index = _selected;
                Apply(() => RouteEdit.MoveTo(_points, index, at) ? index : null);
            }

            ImGui.SameLine();
            if (ImGui.Button("Insert after (my position)"))
            {
                var at = player!.Value;
                var index = _selected;
                Apply(() => RouteEdit.InsertAfter(_points, index, at));
            }
        }

        if (!inZone && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip("Go to the route's zone first: the point takes your position.");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(locked || _points.Count <= 1))
        {
            if (ImGui.Button("Delete"))
            {
                var index = _selected;
                Apply(() => RouteEdit.Delete(_points, index, out var selection) ? selection : null);
            }
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(locked || !inZone))
        {
            if (ImGui.Button("Replay from here"))
            {
                _bench.Start(new Route(name, _territory, _points.ToList()), _selected, saved: !Dirty);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip("Stand on the selected point, then replay the route from it (changes not saved yet included). No emote.");
        }

        using (ImRaii.Disabled(!inZone))
        {
            if (ImGui.Button("Select nearest point"))
            {
                _selected = Enumerable.Range(0, _points.Count).MinBy(i => Vector3.Distance(player!.Value, _points[i].At));
                _scrollToSelected = true;
            }
        }

        if (_goalOf(name) is { } goal)
        {
            ImGui.SameLine();
            using (ImRaii.Disabled(locked))
            {
                if (ImGui.Button("End on the vista"))
                {
                    if (RouteEdit.EndOn(_points.ToList(), goal.At, RouteEdit.AskedReach))
                    {
                        Apply(() => RouteEdit.EndOn(_points, goal.At, RouteEdit.AskedReach) ? _points.Count - 1 : null);
                    }
                    else
                    {
                        Say("Last point not moved: it is on the vista already, more than 3y from it, or a jump.", error: false);
                    }
                }
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.SetTooltip($"Move the last point exactly onto {goal.Label} (the gold mark), at the height it has now. Then Save.");
            }
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!_bench.IsRunning))
        {
            if (ImGui.Button("Stop replay"))
            {
                _bench.Stop();
            }
        }

        if (_bench.Status is { } status)
        {
            ImGui.SameLine();
            ImGui.TextUnformatted(status);
        }
    }

    /// <summary>A jump with no landing point after it: the replay would land anywhere and jump again at once.</summary>
    private static string? LandingWarning(IReadOnlyList<int> missing) =>
        missing.Count == 0 ? null
        : missing.Count == 1 ? $"Jump at point {missing[0] + 1} has no landing point after it"
        : $"Jumps at points {string.Join(", ", missing.Select(i => i + 1))} have no landing point after them";

    private static void DrawLandingWarning(IReadOnlyList<int> missing)
    {
        if (LandingWarning(missing) is not { } warning)
        {
            return;
        }

        using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudRed))
        {
            ImGui.TextWrapped($"{warning} (the next point is a jump, or there is none): the replay would land anywhere "
                              + "and jump again at once. Stand where the jump lands and use \"Insert after\", or untick Jump.");
        }
    }

    private void Save(string name)
    {
        if (!_store.IsCurrent(name, _territory, _loaded!))
        {
            Say("Not saved: this route was recorded or changed since you opened it. \"Discard changes\" loads the new one "
                + "(\"Undo\" then brings your changes back).", error: true);
            _log.Warning($"{name}: route not saved from the editor, it changed on the disk since it was opened");
            return;
        }

        var previous = _loaded?.Route;
        var previousSource = _loaded?.Source;
        if (_store.TrySave(RouteCredit.AfterEdit(previous, name, _territory, _points, _author(), DateTimeOffset.UtcNow)) is { } problem)
        {
            Say($"Not saved: {problem}", error: true);
            _log.Warning($"{name}: route not saved from the editor, {problem}");
            return;
        }

        var warning = LandingWarning(RouteEdit.JumpsWithoutLanding(_points));
        _log.Info($"{name}: route saved from the editor, {_points.Count} points, {_points.Count(p => p.Jump)} jumps (was "
                  + $"{previous?.Points.Count ?? 0} points, {SourceText(previousSource)}), to {_store.PathOf(name)}"
                  + (warning is null ? string.Empty : $"; warning: {warning}"));
        var selected = _selected;
        Load();
        _selected = Math.Min(selected, Math.Max(0, _points.Count - 1));
        Say($"Saved to {_store.PathOf(name)} (previous file kept as .bak), used from the next replay."
            + (_author() is null ? " Set your name in Options > Routes to sign your routes." : string.Empty), error: false);
    }

    private void MarkChecked(string name, string checker)
    {
        if (!_store.IsCurrent(name, _territory, _loaded!))
        {
            Load();
            Say("Not marked: this route was recorded or changed since you opened it. The new one is loaded: replay it first.", error: true);
            _log.Warning($"{name}: not marked as checked, the route changed on the disk since it was opened");
            return;
        }

        var route = RouteCredit.MarkChecked(_loaded!.Route!, checker, DateTimeOffset.Now);
        if (_store.TrySave(route) is { } problem)
        {
            Say($"Check not saved: {problem}", error: true);
            _log.Warning($"{name}: check not saved, {problem}");
            return;
        }

        var selected = _selected;
        Load();
        _selected = Math.Min(selected, Math.Max(0, _points.Count - 1));
        Say($"Route marked as checked: {RouteCredit.Line(route)}.", error: false);
        _log.Info($"{name}: route marked as checked by {checker} ({_points.Count} points), saved to {_store.PathOf(name)}");
    }

    /// <summary>Makes a change that returns the point to select, or null when it was refused; it can be undone.</summary>
    private void Apply(Func<int?> change)
    {
        var before = _points.ToList();
        var selected = _selected;
        if (change() is not { } selection)
        {
            return;
        }

        _history.Record(before, selected);
        _selected = selection;
        _message = null;
    }

    private void Undo(string name)
    {
        if (_history.Undo(_points, _selected) is { } state)
        {
            Restore(state);
            _log.Info($"{name}: undo in the editor, {_points.Count} points");
        }
    }

    private void Redo(string name)
    {
        if (_history.Redo(_points, _selected) is { } state)
        {
            Restore(state);
            _log.Info($"{name}: redo in the editor, {_points.Count} points");
        }
    }

    private void Restore(RouteState state)
    {
        _points.Clear();
        _points.AddRange(state.Points);
        _selected = Math.Clamp(state.Selected, 0, Math.Max(0, _points.Count - 1));
        _scrollToSelected = true;
        _message = null;
    }

    private void Say(string message, bool error)
    {
        _message = message;
        _messageIsError = error;
    }
}
