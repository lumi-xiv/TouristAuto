using System;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace TouristAuto.Game;

/// <summary>Hooks the game function called when a vista is logged, to drop its marker at once.</summary>
public sealed class VistaUnlockHook : IDisposable
{
    // From Tourist (Anna, foophoof).
    private const string Signature = "E8 ?? ?? ?? ?? E9 ?? ?? ?? ?? 8B 4C 24 70 E8";

    private readonly IPluginLog _log;
    private readonly MarkerService _markers;
    private readonly Hook<VistaUnlockedDelegate>? _hook;

    public VistaUnlockHook(IGameInteropProvider interop, IPluginLog log, MarkerService markers)
    {
        _log = log;
        _markers = markers;

        try
        {
            _hook = interop.HookFromSignature<VistaUnlockedDelegate>(Signature, OnVistaUnlocked);
            _hook.Enable();
        }
        catch (Exception e)
        {
            // Not fatal: markers still disappear at the next refresh (5 s).
            _log.Warning(e, "Could not watch the vistas being logged; their markers will go with a delay");
        }
    }

    private delegate nint VistaUnlockedDelegate(ushort index, int a2, int a3);

    public void Dispose() => _hook?.Dispose();

    private nint OnVistaUnlocked(ushort index, int a2, int a3)
    {
        try
        {
            _log.Info($"Vista #{index + 1} logged");
            _markers.OnVistaCompleted(index);
        }
        catch (Exception e)
        {
            _log.Error(e, "Error in vista unlock hook");
        }

        return _hook!.Original(index, a2, a3);
    }
}
