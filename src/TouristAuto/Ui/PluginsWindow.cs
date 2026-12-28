using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using TouristAuto.Domain;
using TouristAuto.Game;
using TouristAuto.Routes;

namespace TouristAuto.Ui;

/// <summary>
/// The other plugins this one works with: what each is for, whether it is there, and a button to install it. Opens by
/// itself once after the login when a required one is missing.
/// </summary>
public sealed class PluginsWindow : ShowableWindow
{
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(1);

    /// <summary>Other plugins may still be loading right after the login.</summary>
    private static readonly TimeSpan CheckAfterLogin = TimeSpan.FromSeconds(15);

    private readonly IDalamudPluginInterface _pi;
    private readonly IClientState _clientState;
    private readonly PluginInstaller _installer;
    private List<IExposedPlugin> _installed = [];
    private DateTime _refreshAt;
    private DateTime? _loggedInAt;
    private bool _checked;

    public PluginsWindow(IDalamudPluginInterface pi, IClientState clientState, PluginInstaller installer)
        : base("TouristAuto plugins##Plugins")
    {
        _pi = pi;
        _clientState = clientState;
        _installer = installer;
        Size = new Vector2(520, 330);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    /// <summary>A required plugin is missing or not loaded: trips or jump puzzles would fail.</summary>
    public bool BlocksTravel
    {
        get
        {
            Refresh();
            return PluginNeeds.BlocksTravel(States());
        }
    }

    public override void PreOpenCheck()
    {
        if (_checked)
        {
            return;
        }

        if (!_clientState.IsLoggedIn)
        {
            _loggedInAt = null;
            return;
        }

        _loggedInAt ??= DateTime.UtcNow;
        if (DateTime.UtcNow - _loggedInAt >= CheckAfterLogin)
        {
            _checked = true;
            if (BlocksTravel)
            {
                Show();
            }
        }
    }

    public override void Draw()
    {
        Refresh();
        foreach (var level in PluginNeeds.All.GroupBy(n => n.Level).OrderBy(g => g.Key))
        {
            ImGui.TextColored(ImGuiColors.DalamudOrange, level.Key.ToString());
            using var table = ImRaii.Table($"plugins-{level.Key}", 3, ImGuiTableFlags.BordersInnerH);
            if (!table)
            {
                continue;
            }

            ImGui.TableSetupColumn("state", ImGuiTableColumnFlags.WidthFixed, 24 * ImGui.GetIO().FontGlobalScale);
            ImGui.TableSetupColumn("plugin", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("action", ImGuiTableColumnFlags.WidthFixed, 235 * ImGui.GetIO().FontGlobalScale);
            foreach (var need in level)
            {
                using var id = ImRaii.PushId(need.InternalName);
                DrawRow(need);
            }
        }
    }

    private void DrawRow(PluginNeed need)
    {
        var state = PluginNeeds.StateOf(need, States());
        var plugin = _installed.Where(p => p.InternalName == need.InternalName).OrderByDescending(p => p.IsLoaded).FirstOrDefault();

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(state == NeedState.Ready ? ImGuiColors.HealerGreen : ImGuiColors.DalamudRed,
                (state == NeedState.Ready ? FontAwesomeIcon.Check : FontAwesomeIcon.Times).ToIconString());
        }

        ImGui.TableNextColumn();
        ImGui.TextUnformatted(plugin is null ? need.InternalName : $"{need.InternalName} v{plugin.Version}");
        using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudGrey))
        {
            ImGui.TextWrapped(state == NeedState.Ready ? need.Use : $"{need.Use} Without it: {char.ToLowerInvariant(need.Without[0])}{need.Without[1..]}");
        }

        if (state == NeedState.Disabled)
        {
            ImGui.TextColored(ImGuiColors.DalamudYellow, "Installed but not loaded");
        }

        if (state == NeedState.Missing && _installer.ErrorOf(need) is { } error)
        {
            using var red = ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudRed);
            ImGui.TextWrapped($"Not installed: {error}");
        }

        ImGui.TableNextColumn();
        switch (state)
        {
            case NeedState.Ready when plugin is { HasConfigUi: true } or { HasMainUi: true }:
                if (ImGuiComponents.IconButton(FontAwesomeIcon.Cog))
                {
                    OpenSettings(plugin);
                }

                break;
            case NeedState.Disabled:
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plug, "Open installer"))
                {
                    _pi.OpenPluginInstallerTo(PluginInstallerOpenKind.InstalledPlugins, need.InternalName);
                }

                break;
            case NeedState.Missing:
                DrawMissing(need);
                break;
        }
    }

    private void DrawMissing(PluginNeed need)
    {
        if (_installer.IsInstalling(need))
        {
            ImGui.TextUnformatted("Installing...");
            return;
        }

        if (_installer.ErrorOf(need) is not null)
        {
            // Dalamud's own installer, the repository having been added by the failed try when it could be.
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plug, "Open installer"))
            {
                _pi.OpenPluginInstallerTo(PluginInstallerOpenKind.AllPlugins, need.InternalName);
            }
        }
        else if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Download, "Install plugin"))
        {
            _installer.Install(need);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(need.Repositories is [var address, ..]
                ? $"From this repository, added to Dalamud if needed:\n{address}"
                : "From Dalamud's official repository.");
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Globe, "Website"))
        {
            Util.OpenLink(need.Website);
        }
    }

    private static void OpenSettings(IExposedPlugin plugin)
    {
        if (plugin.HasConfigUi)
        {
            plugin.OpenConfigUi();
        }
        else
        {
            plugin.OpenMainUi();
        }
    }

    private List<(string InternalName, bool Loaded)> States() => [.. _installed.Select(p => (p.InternalName, p.IsLoaded))];

    private void Refresh()
    {
        if (DateTime.UtcNow >= _refreshAt)
        {
            _refreshAt = DateTime.UtcNow + RefreshEvery;
            _installed = [.. _pi.InstalledPlugins];
        }
    }
}
