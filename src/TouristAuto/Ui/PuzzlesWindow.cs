using System;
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

/// <summary>
/// The jump puzzles by family (vistas for now): how reliable each route is, a button to do one, and "Run all".
/// </summary>
public sealed class PuzzlesWindow : ShowableWindow
{
    private readonly PluginConfig _config;
    private readonly VistaPuzzles _puzzles;
    private readonly RouteTally _tally;
    private readonly Navigator _navigator;
    private readonly TourRunner _tour;
    private readonly PlayerProgress _progress;
    private readonly Func<string?> _busy;
    private readonly Action<Vista> _editRoute;

    /// <param name="busy">Why no trip can start now ("a trip is running"), or null.</param>
    public PuzzlesWindow(PluginConfig config, VistaPuzzles puzzles, RouteTally tally, Navigator navigator, TourRunner tour,
        PlayerProgress progress, Func<string?> busy, Action<Vista> editRoute)
        : base("Jump puzzles###TouristAutoJumpPuzzles")
    {
        _config = config;
        _puzzles = puzzles;
        _tally = tally;
        _navigator = navigator;
        _tour = tour;
        _progress = progress;
        _busy = busy;
        _editRoute = editRoute;
        Size = new Vector2(720, 524);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        if (!_progress.IsLoggedIn)
        {
            ImGui.TextUnformatted("Log in to see the jump puzzles.");
            return;
        }

        var entries = _puzzles.Entries;
        var busy = _busy();
        DrawRunBar(busy);
        ImGui.Separator();

        foreach (var group in PuzzleList.Groups(entries, _config.ShowLocked))
        {
            var flags = group.Family == PuzzleFamily.Vistas ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;
            if (ImGui.CollapsingHeader($"{group.Title} ({group.Entries.Count})###family-{group.Family}", flags))
            {
                DrawGroup(group, busy);
            }
        }
    }

    private void DrawRunBar(string? busy)
    {
        if (_navigator.IsActive || _tour.IsRunning)
        {
            DrawRunning();
            return;
        }

        var todo = PuzzleList.RunOrder(_puzzles.Entries).Select(_puzzles.VistaOf).OfType<Vista>().ToList();
        using (ImRaii.Disabled(busy is not null || todo.Count == 0))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Route, $"Run all ({todo.Count})"))
            {
                _tour.Start(todo, "jump puzzles", puzzleRun: true);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(busy is not null
                ? $"Not now: {busy}."
                : "Do every unlocked jump puzzle that has a route, one after the other. Vistas already logged are replayed.\n"
                  + "A fall does not stop the run. A vista not logged yet and closed (time/weather) is skipped.");
        }

        if (_config is { LastPuzzleRun: { } last, LastPuzzleRunAt: { } at })
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"Last run {at.ToLocalTime().ToString("dd/MM HH:mm", CultureInfo.InvariantCulture)}: {last}");
        }
    }

    private void DrawRunning()
    {
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Stop, "Stop"))
        {
            if (_tour.IsRunning)
            {
                _tour.Stop();
            }
            else
            {
                _navigator.Stop();
            }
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
        var run = _tour is { IsPuzzleRun: true, Current: { } queue } ? $"Run all {Math.Min(queue.Done + 1, queue.Total)}/{queue.Total}: " : string.Empty;
        using var colour = ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudOrange);
        ImGui.TextWrapped(run + (_navigator.Status ?? "next one..."));
    }

    private void DrawGroup(PuzzleGroup group, string? busy)
    {
        using var id = ImRaii.PushId(group.Title);
        if (group.EmptyText is { } empty)
        {
            ImGui.TextDisabled(empty);
        }

        if (group.Entries.Count > 0)
        {
            using var table = ImRaii.Table("puzzles", 6, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.Resizable);
            if (table)
            {
                var scale = ImGuiHelpers.GlobalScale;
                ImGui.TableSetupColumn("Puzzle", ImGuiTableColumnFlags.WidthStretch, 3);
                ImGui.TableSetupColumn("Zone", ImGuiTableColumnFlags.WidthStretch, 2);
                ImGui.TableSetupColumn("Jumps", ImGuiTableColumnFlags.WidthFixed, 50 * scale);
                ImGui.TableSetupColumn("Tries", ImGuiTableColumnFlags.WidthFixed, 60 * scale);
                ImGui.TableSetupColumn("Route", ImGuiTableColumnFlags.WidthStretch, 3);
                ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthFixed, 110 * scale);
                ImGui.TableHeadersRow();
                foreach (var entry in group.Entries)
                {
                    DrawRow(entry, busy);
                }
            }
        }

        if (group.HiddenLocked > 0)
        {
            ImGui.TextDisabled($"{group.HiddenLocked} locked, hidden (Options > Visibility)");
        }
    }

    private void DrawRow(PuzzleEntry entry, string? busy)
    {
        using var id = ImRaii.PushId(entry.RouteName);
        ImGui.TableNextRow();

        ImGui.TableNextColumn();
        // On the line of the buttons, in every column.
        ImGui.AlignTextToFramePadding();
        using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudRed, entry.Locked))
        {
            ImGui.TextWrapped(entry.Number is { } number ? $"#{number:000} {entry.Title}" : entry.Title);
        }

        if (entry.Locked && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Not unlocked yet.");
        }

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextWrapped(entry.Zone);

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        if (entry.HasRoute)
        {
            ImGui.TextUnformatted($"{entry.Points!.Count(p => p.Jump)}");
        }

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        if (entry.Fingerprint is { } fingerprint)
        {
            var tally = _tally.For(entry.RouteName, fingerprint);
            using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudGrey2, tally is null))
            {
                ImGui.TextUnformatted(PuzzleText.Tally(tally));
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(PuzzleText.TallyDetails(tally));
            }
        }

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        DrawRoute(entry);

        ImGui.TableNextColumn();
        DrawActions(entry, busy);
    }

    private void DrawRoute(PuzzleEntry entry)
    {
        if (entry.HasRoute)
        {
            ImGui.TextWrapped(entry.Credit ?? string.Empty);
        }
        else
        {
            ImGui.TextDisabled("no route yet");
        }

        if (entry.After is { } after)
        {
            var before = _puzzles.Entries.FirstOrDefault(e => e.RouteName == after);
            ImGui.TextDisabled($"after {(before?.Number is { } number ? $"#{number:000}" : after)}");
        }

        if (entry.Problem is { } problem)
        {
            ImGui.TextColored(ImGuiColors.DalamudRed, "local route not usable");
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(problem);
            }
        }
    }

    private void DrawActions(PuzzleEntry entry, string? busy)
    {
        if (_puzzles.VistaOf(entry) is not { } vista)
        {
            return;
        }

        using (ImRaii.Disabled(busy is not null))
        {
            if (ImGui.Button("Go"))
            {
                _navigator.Go(vista);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(busy is not null ? $"Not now: {busy}."
                : entry.HasRoute ? "Travel there, do the jump puzzle and play the emote."
                : "Travel to the start of the jump puzzle: the jumps are yours.");
        }

        if (entry.HasRoute)
        {
            ImGui.SameLine();
            if (ImGui.Button("Edit"))
            {
                _editRoute(vista);
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Open the route editor and draw the route on screen.");
            }
        }
        else if (entry.Guide is { } guide)
        {
            ImGui.SameLine();
            if (ImGui.Button("Guide"))
            {
                ImGui.SetClipboardText(guide);
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip($"Copy the link: {guide}");
            }
        }
    }
}
