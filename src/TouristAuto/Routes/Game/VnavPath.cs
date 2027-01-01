using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;

namespace TouristAuto.Routes;

/// <summary>
/// The few vnavmesh IPC calls a route replay needs (https://github.com/awgil/ffxiv_navmesh, IPCProvider.cs): walk
/// through points without pathfinding, the waypoint tolerance, stop, and a path to look at before walking it (going
/// back to a route after a fall). Every call returns false and keeps the reason
/// in <see cref="LastError"/> when vnavmesh is missing or its API changed, instead of throwing.
/// </summary>
public sealed class VnavPath(IDalamudPluginInterface pi, IPluginLog log)
{
    private readonly ICallGateSubscriber<List<Vector3>, bool, object> _moveTo = pi.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
    private readonly ICallGateSubscriber<object> _stop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
    private readonly ICallGateSubscriber<bool> _isRunning = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
    private readonly ICallGateSubscriber<float> _getTolerance = pi.GetIpcSubscriber<float>("vnavmesh.Path.GetTolerance");
    private readonly ICallGateSubscriber<float, object> _setTolerance = pi.GetIpcSubscriber<float, object>("vnavmesh.Path.SetTolerance");
    private readonly ICallGateSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>> _findPath = pi.GetIpcSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>>("vnavmesh.Nav.Pathfind");
    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> _nearestPoint = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPoint");

    public string? LastError { get; private set; }

    /// <summary>Walks through <paramref name="waypoints"/> in order, without pathfinding.</summary>
    public bool MoveAlong(IEnumerable<Vector3> waypoints) => Call(() =>
    {
        _moveTo.InvokeAction(waypoints.ToList(), false);
        return true;
    }, "Path.MoveTo");

    public bool Stop() => Call(() =>
    {
        _stop.InvokeAction();
        return true;
    }, "Path.Stop");

    public bool IsRunning() => Call(() => _isRunning.InvokeFunc(), "Path.IsRunning");

    /// <summary>Distance at which vnavmesh considers a waypoint reached, or null when unavailable.</summary>
    public float? GetTolerance()
    {
        float? result = null;
        Call(() =>
        {
            result = _getTolerance.InvokeFunc();
            return true;
        }, "Path.GetTolerance");
        return result;
    }

    public bool SetTolerance(float tolerance) => Call(() =>
    {
        _setTolerance.InvokeAction(tolerance);
        return true;
    }, "Path.SetTolerance");

    /// <summary>Computes a path on foot without moving the player, or null when vnavmesh refuses. A path that comes back
    /// may not lead to <paramref name="to"/>: see <see cref="RouteResume.PathProblem"/>.</summary>
    public Task<List<Vector3>>? FindPath(Vector3 from, Vector3 to)
    {
        Task<List<Vector3>>? path = null;
        Call(() =>
        {
            path = _findPath.InvokeFunc(from, to, false);
            return true;
        }, "Nav.Pathfind");
        return path;
    }

    /// <summary>There is walkable ground at <paramref name="point"/>, within <paramref name="reach"/> on the ground plane
    /// and <paramref name="height"/> above or below. Without it, vnavmesh paths lead to the nearest ground within 5y,
    /// sometimes the floor below.</summary>
    public bool IsOnMesh(Vector3 point, float reach, float height) =>
        Call(() => _nearestPoint.InvokeFunc(point, reach, height) is not null, "Query.Mesh.NearestPoint");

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
                ? "MappingTheRealm does not answer the vnavmesh calls. Check that it is loaded, then type \"/mtr vnavipc on\"."
                : $"vnavmesh {name} call failed ({e.GetType().Name}): its API may have changed.";
            log.Debug($"vnavmesh {name} unavailable: {e.Message}");
            return false;
        }
        catch (Exception e)
        {
            // vnavmesh itself threw (Nav.Pathfind does while the mesh of the zone is not loaded).
            var cause = e.GetBaseException().Message;
            LastError = $"vnavmesh {name} failed: {cause.TrimEnd('.')}.";
            log.Debug($"vnavmesh {name} failed: {cause}");
            return false;
        }
    }
}
