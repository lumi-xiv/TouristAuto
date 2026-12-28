using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;

namespace TouristAuto.Game;

/// <summary>
/// Lifestream IPC (https://github.com/NightmareXIV/Lifestream, IPC/IPCProvider.cs), used to take the
/// aethernet to zones without a main aetheryte, and to a shard closer to the vista in the other cities. Optional:
/// without Lifestream the first 16 vistas need manual travel, the others are walked to from the main aetheryte.
/// </summary>
public sealed class LifestreamIpc(IDalamudPluginInterface pi, IPluginLog log)
{
    private readonly ICallGateSubscriber<uint, bool> _aethernetTeleportById = pi.GetIpcSubscriber<uint, bool>("Lifestream.AethernetTeleportById");
    private readonly ICallGateSubscriber<bool> _isBusy = pi.GetIpcSubscriber<bool>("Lifestream.IsBusy");
    private readonly ICallGateSubscriber<object> _abort = pi.GetIpcSubscriber<object>("Lifestream.Abort");

    public string? LastError { get; private set; }

    /// <summary>Aethernet to the shard (Aetheryte sheet row). The player must stand near an aetheryte of the same city.</summary>
    public bool AethernetTeleport(uint shardAetheryteId) => Call(() => _aethernetTeleportById.InvokeFunc(shardAetheryteId), "AethernetTeleportById");

    public bool IsAvailable()
    {
        IsBusy();
        return LastError is null;
    }

    public bool IsBusy() => Call(() => _isBusy.InvokeFunc(), "IsBusy");

    public void Abort() => Call(() =>
    {
        _abort.InvokeAction();
        return true;
    }, "Abort");

    private bool Call(Func<bool> call, string name)
    {
        try
        {
            LastError = null;
            return call();
        }
        catch (IpcError e)
        {
            LastError = e is IpcNotReadyError
                ? "Lifestream is not installed or not loaded (needed for the aethernet)."
                : $"Lifestream {name} call failed ({e.GetType().Name}): its API may have changed.";
            log.Debug($"Lifestream {name} unavailable: {e.Message}");
            return false;
        }
    }
}
