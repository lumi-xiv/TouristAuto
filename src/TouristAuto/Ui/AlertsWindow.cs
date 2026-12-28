using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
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

/// <summary>Settings of the alerts sent before a vista opens or closes: pause, chat channel, colours, sounds, Windows.</summary>
public sealed class AlertsWindow : ShowableWindow
{
    /// <summary>Channels that show a message without a sender. Nothing is sent to other players, whatever the channel.</summary>
    private static readonly IReadOnlyList<(XivChatType Type, string Name)> Channels =
    [
        (XivChatType.Echo, "Echo"),
        (XivChatType.SystemMessage, "System message"),
        (XivChatType.Notice, "Notice"),
        (XivChatType.Urgent, "Urgent"),
    ];

    private readonly PluginConfig _config;
    private readonly Action _saveConfig;
    private readonly Notifier _notifier;
    private readonly PluginsWindow _pluginsWindow;
    private bool _canAlertInWindows;
    private DateTime _checkAt;

    public AlertsWindow(PluginConfig config, Action saveConfig, Notifier notifier, PluginsWindow pluginsWindow)
        : base("TouristAuto notifications##Alerts")
    {
        _config = config;
        _saveConfig = saveConfig;
        _notifier = notifier;
        _pluginsWindow = pluginsWindow;
        Size = new Vector2(450, 500);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        Check("Warn before a vista opens or closes", _config.Notify, v => _config.Notify = v);
        using (ImRaii.Disabled(!_config.Notify))
        {
            Check("Skip vistas already completed", _config.AlertSkipCompleted, v => _config.AlertSkipCompleted = v);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("No alerts for vistas already in your sightseeing log, even when they are simulated.");
            }

            var lead = _config.NotifyLeadSeconds;
            ImGui.SetNextItemWidth(FieldWidth);
            if (ImGui.SliderInt("Seconds before", ref lead, VistaAlerts.MinLeadSeconds, VistaAlerts.MaxLeadSeconds, "%d", ImGuiSliderFlags.AlwaysClamp))
            {
                _config.NotifyLeadSeconds = lead;
            }

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                _saveConfig();
            }

            DrawSnooze();
            DrawChat();
            DrawSounds();
            DrawWindows();
        }

        ImGui.Spacing();
        if (ImGui.Button("Send an example"))
        {
            _notifier.SendExamples();
        }
    }

    private static float FieldWidth => 220 * ImGuiHelpers.GlobalScale;

    private void DrawChat()
    {
        Section("Chat");
        Check("Show alerts in chat", _config.AlertInChat, v => _config.AlertInChat = v);
        using var off = ImRaii.Disabled(!_config.AlertInChat);
        Check("Use Dalamud default chat", _config.AlertInDalamudChannel, v => _config.AlertInDalamudChannel = v);
        using (ImRaii.Disabled(_config.AlertInDalamudChannel))
        {
            Choice("Chat channel", Channels, _config.AlertChannel, v => _config.AlertChannel = v);
        }

        Check("Add a <flag> link to the vista", _config.AlertMapLink, v => _config.AlertMapLink = v);
        Choice("Opening text color", Colors, _config.OpensColor, v => _config.OpensColor = v);
        Choice("Closing text color", Colors, _config.ClosesColor, v => _config.ClosesColor = v);
    }

    private void DrawSnooze()
    {
        Choice("Snooze duration", SnoozeDurations, _config.SnoozeMinutes, v => _config.SnoozeMinutes = v);
        ImGui.SameLine();
        var now = DateTimeOffset.UtcNow;
        if (_notifier.Snooze.Left(now) is { } left)
        {
            using var orange = ImRaii.PushColor(ImGuiCol.Button, ImGuiColors.DalamudOrange);
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Bell, $"Resume ({DurationFormat.Compact(left)})"))
            {
                _notifier.Snooze.Stop();
            }
        }
        else if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Moon, $"Snooze {Snooze.NameOf(_config.SnoozeMinutes)}"))
        {
            _notifier.Snooze.Start(TimeSpan.FromMinutes(_config.SnoozeMinutes), now);
        }
    }

    private void DrawSounds()
    {
        Section("Sound");
        Choice("Opening sound", Sounds, _config.OpensSound, v => SetSound(v, s => _config.OpensSound = s));
        Choice("Closing sound", Sounds, _config.ClosesSound, v => SetSound(v, s => _config.ClosesSound = s));

        static void SetSound(uint sound, Action<uint> set)
        {
            set(sound);
            Notifier.PlaySound(sound); // to hear what was chosen
        }
    }

    private void DrawWindows()
    {
        if (DateTime.UtcNow >= _checkAt)
        {
            _checkAt = DateTime.UtcNow.AddSeconds(1);
            _canAlertInWindows = _notifier.CanAlertInWindows;
        }

        Section("Windows");
        using (ImRaii.Disabled(!_canAlertInWindows))
        {
            Check("Show Windows notifications", _config.AlertInWindows, v => _config.AlertInWindows = v);
        }

        if (!_canAlertInWindows)
        {
            ImGui.TextColored(ImGuiColors.DalamudYellow, "NotificationMaster is not loaded.");
            ImGui.SameLine();
            if (ImGui.SmallButton("Show plugins"))
            {
                _pluginsWindow.Show();
            }
        }
    }

    private static IReadOnlyList<(AlertColor Color, string Name)> Colors { get; } =
        [.. Array.ConvertAll(Enum.GetValues<AlertColor>(), c => (c, c.ToString()))];

    private static IReadOnlyList<(uint Sound, string Name)> Sounds { get; } =
        [(0, "None"), .. Enumerable.Range(1, 16).Select(i => ((uint)i, $"Sound {i}"))];

    private static IReadOnlyList<(int Minutes, string Name)> SnoozeDurations { get; } =
        [.. Snooze.Minutes.Select(m => (m, Snooze.NameOf(m)))];

    private static void Section(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(ImGuiColors.DalamudOrange, title);
        ImGui.Separator();
    }

    private void Check(string label, bool value, Action<bool> set)
    {
        if (ImGui.Checkbox(label, ref value))
        {
            set(value);
            _saveConfig();
        }
    }

    private void Choice<T>(string label, IReadOnlyList<(T Value, string Name)> choices, T current, Action<T> set)
    {
        var name = current?.ToString() ?? string.Empty;
        foreach (var choice in choices)
        {
            if (EqualityComparer<T>.Default.Equals(choice.Value, current))
            {
                name = choice.Name;
            }
        }

        ImGui.SetNextItemWidth(FieldWidth);
        using var combo = ImRaii.Combo(label, name);
        if (!combo)
        {
            return;
        }

        foreach (var choice in choices)
        {
            if (ImGui.Selectable(choice.Name, EqualityComparer<T>.Default.Equals(choice.Value, current)))
            {
                set(choice.Value);
                _saveConfig();
            }
        }
    }
}
