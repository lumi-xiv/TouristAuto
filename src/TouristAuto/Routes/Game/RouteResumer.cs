using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace TouristAuto.Routes;

public enum ResumeState
{
    Idle,

    /// <summary>Waiting for the player to stand still after the fall.</summary>
    Settling,

    /// <summary>Asking vnavmesh which point can be walked to. The player does not move.</summary>
    Searching,
    Walking,

    /// <summary>Standing on <see cref="RouteResumer.Point"/>: the replay can start from it.</summary>
    Ready,

    /// <summary>No point can be walked to, or the walk failed: only the start of the route is left.</summary>
    NotFound,

    /// <summary>Teleported meanwhile: nothing to go on with.</summary>
    MovedAway,
}

/// <summary>
/// After a fall, takes the player back to the farthest point of the route that can be walked to (rules in
/// <see cref="RouteResume"/>). Call <see cref="Update"/> every frame from <see cref="Start"/> until it returns
/// <see cref="ResumeState.Ready"/>, <see cref="ResumeState.NotFound"/> or <see cref="ResumeState.MovedAway"/>. Going back
/// to the start of the route is up to the caller, who knows how to travel.
/// </summary>
public sealed class RouteResumer(IObjectTable objects, ICondition condition, IPluginLog log, VnavPath vnav)
{
    private static readonly TimeSpan StillFor = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan WalkStall = TimeSpan.FromSeconds(6);

    private const float WalkTolerance = 0.25f;
    private const float StillMove = 0.05f;

    private readonly List<(int Point, string Why)> _refused = [];
    private IReadOnlyList<RoutePoint> _route = [];
    private int _reached;
    private bool _walk;
    private string _prefix = string.Empty;
    private Queue<int> _candidates = [];
    private Task<List<Vector3>>? _search;
    private Vector3 _searchFrom;
    private float _lowest;
    private float? _savedTolerance;
    private DateTime _since;
    private Vector3 _stillAt;
    private DateTime _stillSince;
    private Vector3? _seenAt;

    public ResumeState State { get; private set; }

    public bool IsActive => State is ResumeState.Settling or ResumeState.Searching or ResumeState.Walking;

    /// <summary>Index of the point chosen, from <see cref="ResumeState.Walking"/> on.</summary>
    public int Point { get; private set; }

    /// <param name="reached">Number of points reached before the fall; 0: only wait for the player to stand still.</param>
    /// <param name="logPrefix">Start of every log line, "#035" for a vista.</param>
    /// <param name="walk">False: only tell which point would be chosen (<see cref="ResumeState.Ready"/> without moving).</param>
    public void Start(IReadOnlyList<RoutePoint> route, int reached, string logPrefix, bool walk = true)
    {
        Stop();
        _route = route;
        _reached = reached;
        _prefix = logPrefix;
        _walk = walk;
        _refused.Clear();
        _candidates = [];
        _seenAt = null;
        Point = 0;
        _stillAt = objects.LocalPlayer?.Position ?? default;
        _stillSince = DateTime.UtcNow;
        Enter(ResumeState.Settling);
    }

    /// <summary>Stops the walk, if one is going on.</summary>
    public void Stop()
    {
        if (State == ResumeState.Walking)
        {
            vnav.Stop();
        }

        Leave(ResumeState.Idle);
    }

    public ResumeState Update()
    {
        if (!IsActive || objects.LocalPlayer is not { } player)
        {
            return State;
        }

        var now = DateTime.UtcNow;
        var position = player.Position;
        if (_seenAt is { } seen && Vector3.Distance(seen, position) > RouteAttempts.TeleportStep)
        {
            if (State == ResumeState.Walking)
            {
                vnav.Stop();
            }

            Leave(ResumeState.MovedAway);
            return State;
        }

        _seenAt = position;
        var jumping = condition[ConditionFlag.Jumping];
        if (jumping || Vector3.Distance(position, _stillAt) > StillMove)
        {
            _stillAt = position;
            _stillSince = now;
        }

        switch (State)
        {
            case ResumeState.Settling:
                Settle(position, now);
                break;
            case ResumeState.Searching:
                Search(position, now);
                break;
            case ResumeState.Walking:
                Walk(position, jumping, now);
                break;
        }

        return State;
    }

    private void Settle(Vector3 position, DateTime now)
    {
        if (now - _stillSince < StillFor)
        {
            if (now - _since > SettleTimeout)
            {
                log.Info($"{_prefix}: still moving {SettleTimeout.TotalSeconds:0}s after the fall ({position})");
                Leave(ResumeState.NotFound);
            }

            return;
        }

        var candidates = RouteResume.Candidates(_route, _reached, position);
        log.Info($"{_prefix}: standing at {position} after point {_reached}/{_route.Count}, {candidates.Count} point(s) to try");
        if (candidates.Count > 0 && !OnMesh(position))
        {
            // Any path would start from another place, the floor below for one.
            candidates = candidates.Where(k => RouteResume.IsAlreadyOn(position, _route[k].At)).ToList();
            log.Info($"{_prefix}: vnavmesh knows no ground here, {candidates.Count} point(s) left (the player stands on them)");
        }

        _candidates = new Queue<int>(candidates);

        Enter(ResumeState.Searching);
    }

    /// <summary>One question to vnavmesh at a time, from the farthest point backwards.</summary>
    private void Search(Vector3 position, DateTime now)
    {
        if (_search is { } search)
        {
            if (!search.IsCompleted)
            {
                if (now - _since > SearchTimeout)
                {
                    GiveUpSearch("out of time");
                }

                return;
            }

            _search = null;
            var asked = _candidates.Dequeue();
            var problem = search.IsCompletedSuccessfully
                ? RouteResume.PathProblem(search.Result, _searchFrom, _route[asked].At)
                : $"vnavmesh failed ({search.Exception?.GetBaseException().Message ?? "cancelled"})";
            if (problem is null)
            {
                Choose(asked, search.Result);
                return;
            }

            _refused.Add((asked, problem));
        }

        while (_candidates.TryPeek(out var next))
        {
            if (now - _since > SearchTimeout)
            {
                GiveUpSearch("out of time");
                return;
            }

            var at = _route[next].At;
            if (RouteResume.IsAlreadyOn(position, at))
            {
                Choose(next, []);
                return;
            }

            if (!OnMesh(at))
            {
                _candidates.Dequeue();
                _refused.Add((next, "not on the mesh"));
                continue;
            }

            _searchFrom = position;
            _search = vnav.FindPath(position, at);
            if (_search is null)
            {
                GiveUpSearch(vnav.LastError ?? "vnavmesh refused");
            }

            return;
        }

        GiveUpSearch("none left");
    }

    private void GiveUpSearch(string why)
    {
        LogRefused();
        log.Info($"{_prefix}: no point to walk back to ({why}, {(DateTime.UtcNow - _since).TotalSeconds:0.0}s)");
        Leave(ResumeState.NotFound);
    }

    private void Choose(int point, IReadOnlyList<Vector3> path)
    {
        Point = point;
        LogRefused();
        log.Info($"{_prefix}: point {point + 1}/{_route.Count} chosen in {(DateTime.UtcNow - _since).TotalSeconds:0.0}s, "
                 + (path.Count == 0 ? "already on it" : $"{RouteResume.Length(path):0.0}y on foot, {path.Count} waypoints"));
        if (!_walk || path.Count == 0)
        {
            Leave(ResumeState.Ready);
            return;
        }

        _lowest = path.Min(p => p.Y);
        _savedTolerance = vnav.GetTolerance();
        vnav.SetTolerance(WalkTolerance);
        // The very path that was checked: asking for another one could lead elsewhere.
        if (!vnav.MoveAlong(path))
        {
            log.Info($"{_prefix}: {vnav.LastError ?? "vnavmesh refused the walk back."}");
            Leave(ResumeState.NotFound);
            return;
        }

        _stillSince = DateTime.UtcNow;
        Enter(ResumeState.Walking);
    }

    private void Walk(Vector3 position, bool jumping, DateTime now)
    {
        if (jumping)
        {
            return;
        }

        var target = _route[Point].At;
        if (!vnav.IsRunning())
        {
            var arrived = RouteResume.IsOn(position, target);
            log.Info($"{_prefix}: walked back in {(now - _since).TotalSeconds:0.0}s, at {position}, "
                     + $"{Vector3.Distance(position, target):0.00}y from point {Point + 1}" + (arrived ? string.Empty : ": not on it"));
            Leave(arrived ? ResumeState.Ready : ResumeState.NotFound);
            return;
        }

        var fell = position.Y < _lowest - RoutePlayer.HeightReach;
        if (fell || now - _stillSince > WalkStall)
        {
            log.Info($"{_prefix}: {(fell ? "fell" : "stuck")} on the way back to point {Point + 1} ({position})");
            vnav.Stop();
            Leave(ResumeState.NotFound);
        }
    }

    private bool OnMesh(Vector3 point) => vnav.IsOnMesh(point, RouteResume.MeshReach, RoutePlayer.HeightReach);

    /// <summary>One line: "unreachable: 45, 44, 41; not on the mesh: 43".</summary>
    private void LogRefused()
    {
        if (_refused.Count > 0)
        {
            log.Info($"{_prefix}: points refused, " + string.Join("; ", _refused.GroupBy(r => r.Why)
                .Select(g => $"{g.Key}: {string.Join(", ", g.Select(r => (r.Point + 1).ToString(CultureInfo.InvariantCulture)))}")));
        }
    }

    private void Enter(ResumeState state)
    {
        State = state;
        _since = DateTime.UtcNow;
    }

    /// <summary>End of the search or of the walk: gives vnavmesh its tolerance back.</summary>
    private void Leave(ResumeState state)
    {
        State = state;
        _search?.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // nobody waits for it any more
        _search = null;
        if (_savedTolerance is { } tolerance)
        {
            vnav.SetTolerance(tolerance);
            _savedTolerance = null;
        }
    }
}
