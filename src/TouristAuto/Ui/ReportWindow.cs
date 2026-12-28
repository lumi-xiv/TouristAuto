using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using TouristAuto.Domain;
using TouristAuto.Game;
using TouristAuto.Routes;

namespace TouristAuto.Ui;

/// <summary>
/// Everything that went wrong or was tested, in one place: the plugin log, the last tour, the last dry run and which
/// vistas are proven.
/// "Copy report" puts a plain-text report in the clipboard, ready to send, so nobody has to dig in /xllog.
/// </summary>
public sealed class ReportWindow : ShowableWindow
{
    private readonly ReportLog _report;
    private readonly Func<IReadOnlyList<TourResult>> _lastTour;
    private readonly Func<ReportHeader> _header;
    private readonly CheckRecorder _checks;

    private IReadOnlyList<DryRunEntry> _dryRun = [];
    private bool _selectDryRun;

    /// <param name="lastTour">Results of the tour started last, whatever its kind.</param>
    public ReportWindow(ReportLog report, Func<IReadOnlyList<TourResult>> lastTour, Func<ReportHeader> header, CheckRecorder checks)
        : base("TouristAuto report##Report")
    {
        _report = report;
        _lastTour = lastTour;
        _header = header;
        _checks = checks;
        Size = new Vector2(620, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void ShowDryRun(IReadOnlyList<DryRunEntry> entries)
    {
        _dryRun = entries;
        _selectDryRun = true;
        Show();
    }

    public override void Draw()
    {
        var log = _report.Snapshot();
        var tour = _lastTour();

        if (ImGui.Button("Copy report"))
        {
            ImGui.SetClipboardText(ReportFormatter.Format(_header(), tour, _dryRun, log, _checks.Entries()));
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Copy the log, the last tour, the last dry run and the checks as text, to send with a bug report.");
        }

        ImGui.SameLine();
        if (ImGui.Button("Clear log"))
        {
            _report.Clear();
        }

        using var tabs = ImRaii.TabBar("report-tabs");
        if (!tabs)
        {
            return;
        }

        using (var logTab = ImRaii.TabItem($"Log ({log.Count})###log"))
        {
            if (logTab)
            {
                DrawLines(log.Select(e => (ReportFormatter.Line(e), Colour(e.Level))));
            }
        }

        using (var tourTab = ImRaii.TabItem($"Tour ({tour.Count})###tour"))
        {
            if (tourTab)
            {
                if (tour.Count > 0)
                {
                    ImGui.TextUnformatted(ReportFormatter.Summary(tour.ToList()));
                }

                DrawLines(tour.Select(r => (ReportFormatter.Line(r), Colour(r.Outcome))));
            }
        }

        DrawChecks();

        var flags = _selectDryRun ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        _selectDryRun = false;
        using (var dryTab = ImRaii.TabItem($"Dry run ({_dryRun.Count})###dryrun", flags))
        {
            if (dryTab)
            {
                if (_dryRun.Count == 0)
                {
                    ImGui.TextWrapped("Run it from the main window: Test > Dry run. Walkable ground is only checked in the zone you are in.");
                }

                var ordered = _dryRun.OrderBy(e => e.Problem is null).ThenBy(e => e.Number);
                DrawLines(ordered.Select(e => (ReportFormatter.Line(e), e.Problem is null ? (Vector4?)null : ImGuiColors.DalamudOrange)));
            }
        }
    }

    private void DrawChecks()
    {
        var checks = _checks.Entries();
        using var tab = ImRaii.TabItem($"Checks ({ReportFormatter.Proven(checks)}/{checks.Count})###checks");
        if (!tab)
        {
            return;
        }

        ImGui.TextWrapped(ReportFormatter.Summary(checks));
        if (ImGui.Button("Copy for checks.jsonc"))
        {
            ImGui.SetClipboardText(_checks.Export());
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Copy the proven vistas, to ship them with the plugin. To check the others: Tour window, \"not checked yet\".");
        }

        DrawLines(ReportFormatter.Problems(checks).Select(line => (line, (Vector4?)ImGuiColors.DalamudOrange)));
    }

    private static Vector4? Colour(ReportLevel level) => level switch
    {
        ReportLevel.Error => ImGuiColors.DalamudRed,
        ReportLevel.Warning => ImGuiColors.DalamudOrange,
        _ => null,
    };

    private static Vector4? Colour(TourOutcome outcome) => outcome switch
    {
        TourOutcome.Logged or TourOutcome.SimulatedOk => ImGuiColors.ParsedGreen,
        TourOutcome.Failed or TourOutcome.Interrupted or TourOutcome.Stopped => ImGuiColors.DalamudOrange,
        _ => null,
    };

    private static void DrawLines(IEnumerable<(string Text, Vector4? Colour)> lines)
    {
        using var child = ImRaii.Child("lines", Vector2.Zero, true);
        if (!child)
        {
            return;
        }

        foreach (var (text, colour) in lines)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, colour.GetValueOrDefault(), colour.HasValue))
            {
                ImGui.TextWrapped(text);
            }
        }
    }
}
