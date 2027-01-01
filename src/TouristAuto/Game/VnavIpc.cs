using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;

namespace TouristAuto.Game;

/// <summary>
/// vnavmesh IPC (https://github.com/awgil/ffxiv_navmesh, IPCProvider.cs). Every call returns false
/// and logs the reason when vnavmesh is missing or not ready, instead of throwing.
/// </summary>
public sealed class VnavIpc(IDalamudPluginInterface pi, IPluginLog log)
{
    private readonly ICallGateSubscriber<bool> _isReady = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
    private readonly ICallGateSubscriber<Vector3, bool, bool> _pathfindAndMoveTo = pi.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
    private readonly ICallGateSubscriber<object> _stop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
    private readonly ICallGateSubscriber<bool> _isRunning = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
    private readonly ICallGateSubscriber<bool> _pathfindInProgress = pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");

    private readonly ICallGateSubscriber<float> _buildProgress = pi.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress");
    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> _nearestPoint = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPoint");

    private readonly ICallGateSubscriber<Vector3, bool, float, Vector3?> _pointOnFloor = pi.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");

    private readonly ICallGateSubscriber<List<Vector3>, bool, object> _pathMoveTo = pi.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
    private readonly ICallGateSubscriber<float> _getTolerance = pi.GetIpcSubscriber<float>("vnavmesh.Path.GetTolerance");
    private readonly ICallGateSubscriber<float, object> _setTolerance = pi.GetIpcSubscriber<float, object>("vnavmesh.Path.SetTolerance");

    public string? LastError { get; private set; }

    /// <summary>Goes through <paramref name="waypoints"/> in order, without pathfinding.</summary>
    public bool MoveAlong(IEnumerable<Vector3> waypoints, bool fly = false) => Call(() =>
    {
        _pathMoveTo.InvokeAction(waypoints.ToList(), fly);
        return true;
    }, "Path.MoveTo");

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

    /// <summary>Floor point below <paramref name="point"/> (vertical search), or null.</summary>
    public Vector3? PointOnFloor(Vector3 point, float halfExtentXz)
    {
        Vector3? result = null;
        Call(() =>
        {
            result = _pointOnFloor.InvokeFunc(point, false, halfExtentXz);
            return true;
        }, "Query.Mesh.PointOnFloor");
        return result;
    }

    public bool IsReady() => Call(() => _isReady.InvokeFunc(), "Nav.IsReady");

    /// <summary>Navmesh build progress, 0 to 1, or a negative value when no build is running.</summary>
    public float BuildProgress()
    {
        var progress = -1f;
        Call(() =>
        {
            progress = _buildProgress.InvokeFunc();
            return true;
        }, "Nav.BuildProgress");
        return progress;
    }

    /// <summary>Closest walkable point within the given extents, or null if there is none (or vnavmesh is unavailable).</summary>
    public Vector3? NearestPoint(Vector3 point, float halfExtentXz, float halfExtentY)
    {
        Vector3? result = null;
        Call(() =>
        {
            result = _nearestPoint.InvokeFunc(point, halfExtentXz, halfExtentY);
            return true;
        }, "Query.Mesh.NearestPoint");
        return result;
    }

    public bool IsBusy() => Call(() => _isRunning.InvokeFunc() || _pathfindInProgress.InvokeFunc(), "Path.IsRunning");

    /// <summary>vnavmesh is computing a path (the player stands still meanwhile: not "stuck").</summary>
    public bool IsPathfinding() => Call(() => _pathfindInProgress.InvokeFunc(), "SimpleMove.PathfindInProgress");

    /// <summary>vnavmesh is moving the player along a computed path.</summary>
    public bool IsPathRunning() => Call(() => _isRunning.InvokeFunc(), "Path.IsRunning");

    public bool MoveTo(Vector3 destination, bool fly)
    {
        if (!IsReady())
        {
            LastError ??= "vnavmesh navmesh is not ready yet (still building or zone not loaded).";
            return false;
        }

        return Call(() => _pathfindAndMoveTo.InvokeFunc(destination, fly), "SimpleMove.PathfindAndMoveTo");
    }

    public bool Stop() => Call(() =>
    {
        _stop.InvokeAction();
        return true;
    }, "Path.Stop");

    private bool Call(Func<bool> call, string name)
    {
        try
        {
            LastError = null;
            return call();
        }
        catch (IpcError e)
        {
            // IpcNotReadyError (plugin absent) and signature mismatches (vnavmesh API changed) both derive from IpcError.
            LastError = e is IpcNotReadyError
                ? "MappingTheRealm does not answer the vnavmesh calls. Check that it is loaded, then type \"/mtr vnavipc on\"."
                : $"vnavmesh {name} call failed ({e.GetType().Name}): its API may have changed.";
            log.Debug($"vnavmesh {name} unavailable: {e.Message}");
            return false;
        }
    }
}
