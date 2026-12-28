using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Plugin.Services;
using TouristAuto.Config;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// Shows the vista marker on ARR vistas (later expansions have one natively, until logged: simulated ones get this
/// one back, see <see cref="MarkerRule"/>), one VFX per state:
/// available, waiting for its time/weather, or locked (#21-80 before the first 20 are logged).
/// Markers are diffed every few seconds, so only changed ones are respawned.
/// </summary>
public sealed class MarkerService : IDisposable
{
    private const string AvailablePath = "bgcommon/world/common/vfx_for_live/eff/b0810_tnsk_y.avfx";
    private const string WaitingPath = "bgcommon/world/common/vfx_for_live/eff/b0132_rass_y.avfx";
    private const string LockedPath = "bgcommon/world/common/vfx_for_live/eff/b0131_rasp_y.avfx";

    // The original raised markers by one yalm above the Level point.
    private static readonly Vector3 MarkerOffset = new(0, 1f, 0);
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(5);

    private readonly IFramework _framework;
    private readonly IClientState _clientState;
    private readonly PluginConfig _config;
    private readonly VistaCatalog _catalog;
    private readonly PlayerProgress _progress;
    private readonly VfxService _vfx;
    private readonly Dictionary<int, string> _shown = [];
    private readonly HashSet<int> _justCompleted = [];
    private DateTime _nextRefresh = DateTime.MinValue;
    private int? _target;

    public MarkerService(IFramework framework, IClientState clientState, PluginConfig config, VistaCatalog catalog, PlayerProgress progress, VfxService vfx)
    {
        _framework = framework;
        _clientState = clientState;
        _config = config;
        _catalog = catalog;
        _progress = progress;
        _vfx = vfx;

        _clientState.TerritoryChanged += OnTerritoryChanged;
        _framework.Update += OnUpdate;
    }

    /// <summary>Index of the vista the plugin is going to, or null.</summary>
    public Func<int?> Target { get; set; } = () => null;

    public void RefreshNow() => _nextRefresh = DateTime.MinValue;

    /// <summary>Called by the unlock hook, before the game state reflects the completion.</summary>
    public void OnVistaCompleted(int index)
    {
        _justCompleted.Add(index);
        if (_shown.Remove(index))
        {
            _vfx.QueueRemove(index);
        }
    }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        _clientState.TerritoryChanged -= OnTerritoryChanged;
        _vfx.QueueRemoveAll();
    }

    private void OnTerritoryChanged(uint territory)
    {
        _shown.Clear();
        _justCompleted.Clear();
        _vfx.QueueRemoveAll();
        RefreshNow();
    }

    private void OnUpdate(IFramework framework)
    {
        var target = Target();
        if (target == _target && DateTime.UtcNow < _nextRefresh)
        {
            return;
        }

        _target = target;
        _nextRefresh = DateTime.UtcNow + RefreshInterval;

        var desired = new Dictionary<int, (string Path, Vector3 Position)>();
        if (_progress.IsLoggedIn)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var vista in _catalog.Vistas)
            {
                if (vista.TerritoryId != _clientState.TerritoryType || _justCompleted.Contains(vista.Index)
                    || !MarkerRule.Shows(vista.IsArr, _progress.IsLoggedByGame(vista), _progress.IsSimulated(vista), _config.ShowArrMarkers, vista.Index == target))
                {
                    continue;
                }

                var path = !_progress.IsUnlocked(vista) ? LockedPath
                    : vista.Conditions.IsAvailableAt(now) ? AvailablePath
                    : WaitingPath;
                desired[vista.Index] = (path, vista.LevelPosition + MarkerOffset);
            }
        }

        foreach (var index in _shown.Keys)
        {
            if (!desired.ContainsKey(index))
            {
                _vfx.QueueRemove(index);
            }
        }

        foreach (var (index, (path, position)) in desired)
        {
            if (!_shown.TryGetValue(index, out var current) || current != path)
            {
                _vfx.QueueSpawn(index, path, position);
            }
        }

        _shown.Clear();
        foreach (var (index, (path, _)) in desired)
        {
            _shown[index] = path;
        }
    }
}
