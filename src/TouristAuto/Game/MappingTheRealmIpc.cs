using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;

namespace TouristAuto.Game;

/// <summary>
/// MappingTheRealm (https://github.com/PunishXIV/MappingTheRealm) does the whole trip to a place, teleport
/// included. Only its public IPC is called, by name.
/// </summary>
public sealed class MappingTheRealmIpc(IDalamudPluginInterface pi, IPluginLog log)
{
    /// <summary>The options this plugin sets. Dalamud copies them by property name into the type of the other plugin.</summary>
    public sealed record TripOptions
    {
        public bool? LandAndDismount { get; init; }

        /// <summary>A trip of this plugin that is still stopping does not make the next one "busy".</summary>
        public bool? ReplaceOwnRoute { get; init; }

        /// <summary>NPCs that move the player elsewhere; null leaves the player's own setting.</summary>
        public bool? UseWarps { get; init; }
        public bool? UseMount { get; init; }
        public bool? UseFlight { get; init; }
        public bool? UseAetherytes { get; init; }
        public bool? UseAethernet { get; init; }
        public bool? UseChocoboPorter { get; init; }

        /// <summary>The last part, from the landing to the vista: no teleport to try another way around.</summary>
        public static TripOptions OnFoot { get; } = new()
        {
            LandAndDismount = true, ReplaceOwnRoute = true, UseWarps = false, UseMount = false, UseFlight = false,
            UseAetherytes = false, UseAethernet = false, UseChocoboPorter = false,
        };
    }

    private readonly ICallGateSubscriber<int> _version = pi.GetIpcSubscriber<int>("MappingTheRealm.ApiVersion");
    private readonly ICallGateSubscriber<uint, Vector3, float, bool, TripOptions?, Task> _pathToArea =
        pi.GetIpcSubscriber<uint, Vector3, float, bool, TripOptions?, Task>("MappingTheRealm.PathToArea");
    private readonly ICallGateSubscriber<uint, Vector3, TripOptions?, Task> _pathTo =
        pi.GetIpcSubscriber<uint, Vector3, TripOptions?, Task>("MappingTheRealm.PathTo");
    private readonly ICallGateSubscriber<bool> _isPathing = pi.GetIpcSubscriber<bool>("MappingTheRealm.IsPathing");
    private readonly ICallGateSubscriber<bool> _isPathingForCaller = pi.GetIpcSubscriber<bool>("MappingTheRealm.IsPathingForCaller");
    private readonly ICallGateSubscriber<Vector3, bool?> _isLandable = pi.GetIpcSubscriber<Vector3, bool?>("MappingTheRealm.IsLandable");
    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> _nearestGround =
        pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("MappingTheRealm.GetNearestPointOnMesh");
    private readonly ICallGateSubscriber<Vector3, bool, float, Vector3?> _floor =
        pi.GetIpcSubscriber<Vector3, bool, float, Vector3?>("MappingTheRealm.GetFloor");
    private readonly ICallGateSubscriber<Vector3, Vector3, bool, CancellationToken, Task<Vector3[]>> _findPath =
        pi.GetIpcSubscriber<Vector3, Vector3, bool, CancellationToken, Task<Vector3[]>>("MappingTheRealm.CalculatePath");
    private readonly ICallGateSubscriber<object> _stop = pi.GetIpcSubscriber<object>("MappingTheRealm.Stop");

    /// <summary>
    /// Asks for a trip that ends on foot within <paramref name="radius"/> of <paramref name="goal"/>, height included.
    /// The task ends with the trip, and fails with the reason when there is one.
    /// </summary>
    /// <param name="withoutWarps">Never through an NPC that moves the player elsewhere.</param>
    /// <param name="withoutPorter">Never on a rented chocobo: slower than a flight, and it follows its own road (#050,
    /// 26/12/2026: a minute, to end 723 yalms from the vista).</param>
    /// <param name="onFoot">The whole way, without any other means of travel.</param>
    public Task? Start(uint territory, Vector3 goal, float radius, bool withoutWarps, bool withoutPorter, bool onFoot, out string? error)
    {
        return Start(() => _pathToArea.InvokeFunc(territory, goal, radius, true, onFoot ? TripOptions.OnFoot
                : new TripOptions { LandAndDismount = true, ReplaceOwnRoute = true, UseWarps = withoutWarps ? false : null, UseChocoboPorter = withoutPorter ? false : null }), out error);
    }

    /// <summary>
    /// Asks for a trip to that very point: within a radius MappingTheRealm picks the point itself, and may pick one no flight
    /// gets down to, 0.4 yalm from one that does (#045, 26/12/2026). The player may still be on the mount at the end.
    /// For zones where the player can fly: never on a rented chocobo.
    /// </summary>
    public Task? StartExact(uint territory, Vector3 point, out string? error) =>
        Start(() => _pathTo.InvokeFunc(territory, point, new TripOptions { ReplaceOwnRoute = true, UseChocoboPorter = false }), out error);

    private Task? Start(Func<Task> trip, out string? error)
    {
        try
        {
            log.Info($"MappingTheRealm IPC version {_version.InvokeFunc()}");
            error = null;
            return trip();
        }
        catch (Exception e)
        {
            // An error inside MappingTheRealm comes wrapped, not as an IpcError.
            error = e switch
            {
                IpcNotReadyError => "MappingTheRealm is not installed, not loaded, or still starting.",
                IpcError => $"MappingTheRealm call failed ({e.GetType().Name}): its API may have changed.",
                _ => $"MappingTheRealm failed: {(e.InnerException ?? e).Message}",
            };
            log.Warning(e, error);
            return null;
        }
    }

    /// <summary>Does the ground there accept a mount, in the current zone? Null when it is not known. It does not tell whether a
    /// mount can get down to it (#045, 26/12/2026: yes, but under a roof): <see cref="FindPath"/> does.</summary>
    public bool? IsLandable(Vector3 point) => Ask(() => _isLandable.InvokeFunc(point));

    /// <summary>The closest ground to a point of the current zone; null as well while the ground is not loaded.</summary>
    public Vector3? NearestGround(Vector3 point, float beside, float above) => Ask(() => _nearestGround.InvokeFunc(point, beside, above));

    /// <summary>The floor below a point of the current zone, somewhere the player can get to.</summary>
    public Vector3? Floor(Vector3 point, float beside) => Ask(() => _floor.InvokeFunc(point, false, beside));

    /// <summary>The way on foot, or in flight down to the ground; empty when there is none.</summary>
    public Task<Vector3[]>? FindPath(Vector3 from, Vector3 to, bool fly, CancellationToken token)
    {
        try
        {
            return _findPath.InvokeFunc(from, to, fly, token);
        }
        catch (Exception e)
        {
            log.Debug($"MappingTheRealm CalculatePath unavailable: {e.Message}");
            return null;
        }
    }

    /// <summary>These questions only help to choose a better trip: without an answer the usual one goes on.</summary>
    private T? Ask<T>(Func<T?> question) where T : struct
    {
        try
        {
            return question();
        }
        catch (Exception e)
        {
            log.Debug($"MappingTheRealm did not answer: {e.Message}");
            return null;
        }
    }

    /// <summary>MappingTheRealm is moving the player for something else: its own window, or another plugin (Questionable).</summary>
    public bool IsBusyForOthers()
    {
        try
        {
            return _isPathing.InvokeFunc() && !_isPathingForCaller.InvokeFunc();
        }
        catch (IpcError)
        {
            return false; // not installed: nothing of its own is moving the player
        }
        catch (Exception e)
        {
            log.Debug($"MappingTheRealm did not answer: {e.Message}");
            return false;
        }
    }

    /// <summary>The trip was refused because another one is running (error code of its queue).</summary>
    public static bool IsBusyError(Exception failure) => failure.Data["MappingTheRealm.Code"] as string == "Busy";

    /// <summary>Stops the trip asked by this plugin (another plugin's trip goes on).</summary>
    public void Stop()
    {
        try
        {
            _stop.InvokeAction();
        }
        catch (Exception e)
        {
            log.Debug($"MappingTheRealm Stop unavailable: {e.Message}");
        }
    }
}
