using System;
using System.Linq;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using NotificationMasterAPI;
using TouristAuto.Config;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// Warns N seconds before a vista opens or closes. Runs on its own ticker, so it works with the
/// window closed (TouristMod scheduled from the window's Draw). A notification fires when its
/// moment falls between two ticks: no background tasks, nothing to cancel.
/// Written in the game chat, and shown by Windows when NotificationMaster is there; each can be turned off.
/// </summary>
public sealed class Notifier : IDisposable
{
    private readonly IFramework _framework;
    private readonly IChatGui _chat;
    private readonly IPluginLog _log;
    private readonly IDalamudPluginInterface _pi;
    private readonly PluginConfig _config;
    private readonly VistaCatalog _catalog;
    private readonly PlayerProgress _progress;
    private readonly AvailabilityCache _availability;
    private readonly UserPositions _positions;
    private readonly NotificationMasterApi _notificationMaster;
    private DateTimeOffset _lastTick = DateTimeOffset.UtcNow;

    public Notifier(IFramework framework, IChatGui chat, IPluginLog log, IDalamudPluginInterface pi, PluginConfig config, VistaCatalog catalog, PlayerProgress progress, AvailabilityCache availability, UserPositions positions)
    {
        _framework = framework;
        _chat = chat;
        _log = log;
        _pi = pi;
        _config = config;
        _catalog = catalog;
        _progress = progress;
        _availability = availability;
        _positions = positions;
        _notificationMaster = new NotificationMasterApi(pi);
        _framework.Update += OnUpdate;
    }

    public Snooze Snooze { get; } = new();

    /// <summary>NotificationMaster is loaded: Windows notifications are possible.</summary>
    public bool CanAlertInWindows => _notificationMaster.IsIPCReady();

    /// <summary>Tells something in a Windows notification, when the player wants them for the alerts.</summary>
    public void TellInWindows(string message)
    {
        if (_config.AlertInWindows)
        {
            _notificationMaster.DisplayTrayNotification("TouristAuto", message);
        }
    }

    /// <summary>Sends an example of each alert now, with the player's settings.</summary>
    public void SendExamples()
    {
        var vista = _catalog.Vistas.First(v => !v.Conditions.IsUnconditional);
        var lead = VistaAlerts.LeadOf(_config.NotifyLeadSeconds);
        Send(AlertKind.Opens, vista, "Example: " + VistaAlerts.Text(AlertKind.Opens, vista.Number, vista.Name, lead));
        Send(AlertKind.Closes, vista, "Example: " + VistaAlerts.Text(AlertKind.Closes, vista.Number, vista.Name, lead));
    }

    public void Dispose() => _framework.Update -= OnUpdate;

    private void OnUpdate(IFramework framework)
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastTick < TimeSpan.FromSeconds(1))
        {
            return;
        }

        var previous = _lastTick;
        _lastTick = now;

        if (!_config.Notify || !_progress.IsLoggedIn)
        {
            return;
        }

        var lead = VistaAlerts.LeadOf(_config.NotifyLeadSeconds);
        foreach (var vista in _catalog.Vistas)
        {
            if (vista.Conditions.IsUnconditional || !VistaAlerts.Wants(_progress.IsLoggedByGame(vista), _config.AlertSkipCompleted)
                || !_progress.IsUnlocked(vista))
            {
                continue;
            }

            if (_availability.Get(vista.Index, vista.Conditions, now) is not { } window)
            {
                continue;
            }

            if (VistaAlerts.Due(window, lead, previous, now) is { } kind)
            {
                var left = (kind == AlertKind.Opens ? window.Start : window.End) - now;
                var message = VistaAlerts.Text(kind, vista.Number, vista.Name, left);
                if (Snooze.Left(now) is null)
                {
                    Send(kind, vista, message);
                }
                else
                {
                    _log.Info($"alert \"{message}\" not sent: snoozed");
                }
            }
        }
    }

    /// <summary>Plays one of the game's 16 chat sounds; 0 plays nothing.</summary>
    public static void PlaySound(uint sound)
    {
        if (sound is >= 1 and <= 16)
        {
            UIGlobals.PlayChatSoundEffect(sound);
        }
    }

    private void Send(AlertKind kind, Vista vista, string message)
    {
        var chat = "off";
        if (_config.AlertInChat)
        {
            var channel = _config.AlertInDalamudChannel ? _pi.GeneralChatType : _config.AlertChannel;
            chat = channel.ToString();
            _chat.Print(new XivChatEntry { Type = channel, Message = ChatText(kind, vista, message) });
        }

        var windows = "off";
        if (_config.AlertInWindows)
        {
            windows = _notificationMaster.DisplayTrayNotification("TouristAuto", message) ? "sent" : "not sent (NotificationMaster missing?)";
        }

        var sound = kind == AlertKind.Opens ? _config.OpensSound : _config.ClosesSound;
        PlaySound(sound);
        _log.Info($"alert \"{message}\", chat: {chat}, Windows: {windows}, sound: {(sound == 0 ? "none" : sound)}");
    }

    private SeString ChatText(AlertKind kind, Vista vista, string message)
    {
        var color = VistaAlerts.GameColorOf(kind == AlertKind.Opens ? _config.OpensColor : _config.ClosesColor);
        var text = new SeStringBuilder().AddText("[TouristAuto] ");
        text = color == 0 ? text.AddText(message) : text.AddUiForeground(message, color);
        if (_config.AlertMapLink)
        {
            // Raw map link coordinates are thousandths of a yalm.
            var at = _positions.TargetFor(vista);
            text.AddText(" ").Append(SeString.CreateMapLink(vista.TerritoryId, vista.MapId, (int)(at.X * 1000), (int)(at.Z * 1000)));
        }

        return text.Build();
    }
}
