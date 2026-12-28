using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Dalamud.Plugin.Services;
using Dalamud.Utility.Signatures;

namespace TouristAuto.Game;

/// <summary>
/// Spawns static VFX in the world. From Tourist (Anna, foophoof), itself from
/// https://git.anna.lgbt/anna/OrangeGuidanceTomestone/src/branch/main/client/Vfx.cs.
/// Calls are queued and executed on the framework thread, at most ~1 ms per frame.
/// Positions are world coordinates (X, Y = height, Z), used as is.
/// </summary>
public sealed unsafe class VfxService : IDisposable
{
    private static readonly byte[] Pool = "Client.System.Scheduler.Instance.VfxObject\0"u8.ToArray();

    private readonly IFramework _framework;
    private readonly IPluginLog _log;
    private readonly Lock _lock = new();
    private readonly Dictionary<int, nint> _spawned = [];
    private readonly Queue<Action> _queue = new();

#pragma warning disable CS0649 // assigned by InitializeFromAttributes
    [Signature("E8 ?? ?? ?? ?? F3 0F 10 35 ?? ?? ?? ?? 48 89 43 08")]
    private readonly delegate* unmanaged<byte*, byte*, VfxStruct*> _staticVfxCreate;

    [Signature("E8 ?? ?? ?? ?? ?? ?? ?? 8B 4A ?? 85 C9")]
    private readonly delegate* unmanaged<VfxStruct*, float, int, ulong> _staticVfxRun;

    [Signature("40 53 48 83 EC 20 48 8B D9 48 8B 89 ?? ?? ?? ?? 48 85 C9 74 28 33 D2 E8 ?? ?? ?? ?? 48 8B 8B ?? ?? ?? ?? 48 85 C9")]
    private readonly delegate* unmanaged<VfxStruct*, nint> _staticVfxRemove;
#pragma warning restore CS0649

    public VfxService(IFramework framework, IPluginLog log, IGameInteropProvider interop)
    {
        _framework = framework;
        _log = log;
        try
        {
            interop.InitializeFromAttributes(this);
        }
        catch (Exception e)
        {
            // Not fatal: only the markers are missing.
            _log.Warning(e, "The marker functions of the game were not found (game update?): no markers");
            return;
        }

        IsAvailable = true;
        _framework.Update += OnUpdate;
    }

    /// <summary>False when the game's functions were not found, usually after a game update: nothing is drawn.</summary>
    public bool IsAvailable { get; }

    public void QueueSpawn(int id, string path, Vector3 position)
    {
        if (!IsAvailable)
        {
            return;
        }

        lock (_lock)
        {
            _queue.Enqueue(() =>
            {
                RemoveNow(id);
                var vfx = SpawnStatic(path, position);
                if (vfx != null)
                {
                    _spawned[id] = (nint)vfx;
                }
                else
                {
                    _log.Warning($"VFX {path} for vista #{id + 1} could not be created");
                }
            });
        }
    }

    public void QueueRemove(int id)
    {
        if (!IsAvailable)
        {
            return;
        }

        lock (_lock)
        {
            _queue.Enqueue(() => RemoveNow(id));
        }
    }

    public void QueueRemoveAll()
    {
        if (!IsAvailable)
        {
            return;
        }

        lock (_lock)
        {
            _queue.Enqueue(RemoveAllNow);
        }
    }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        lock (_lock)
        {
            _queue.Clear();
            RemoveAllNow();
        }
    }

    private void OnUpdate(IFramework framework)
    {
        var start = Environment.TickCount64;
        while (Environment.TickCount64 - start < 1)
        {
            Action? action;
            lock (_lock)
            {
                if (!_queue.TryDequeue(out action))
                {
                    return;
                }
            }

            try
            {
                action();
            }
            catch (Exception e)
            {
                _log.Error(e, "VFX action failed");
            }
        }
    }

    private void RemoveNow(int id)
    {
        if (_spawned.Remove(id, out var ptr) && ptr != 0)
        {
            _staticVfxRemove((VfxStruct*)ptr);
        }
    }

    private void RemoveAllNow()
    {
        foreach (var ptr in _spawned.Values)
        {
            if (ptr != 0)
            {
                _staticVfxRemove((VfxStruct*)ptr);
            }
        }

        _spawned.Clear();
    }

    private VfxStruct* SpawnStatic(string path, Vector3 position)
    {
        var bytes = Encoding.UTF8.GetBytes(path + "\0");
        VfxStruct* vfx;
        fixed (byte* p = bytes)
        fixed (byte* pool = Pool)
        {
            vfx = _staticVfxCreate(p, pool);
        }

        if (vfx == null)
        {
            return null;
        }

        vfx->Position = position;
        vfx->Rotation = Quaternion.Zero;
        vfx->Flags |= 2;
        vfx->Unknown0 = 0;
        vfx->UnknownV3 = Vector3.Zero;

        _staticVfxRun(vfx, 1.0f, -1);
        return vfx;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct VfxStruct
    {
        [FieldOffset(0x38)] public nint Flags;
        [FieldOffset(0x50)] public Vector3 Position;
        [FieldOffset(0x60)] public Quaternion Rotation;
        [FieldOffset(0x70)] public Vector3 Scale;
        [FieldOffset(0x280)] public Vector3 UnknownV3;
        [FieldOffset(0x28C)] public int Unknown0;
    }
}
