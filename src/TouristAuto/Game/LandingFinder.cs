using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <param name="Known">False when no answer came in time.</param>
/// <param name="OnFoot">The goal is near, and a walk without a bad fall leads there.</param>
/// <param name="Flight">Where a flight gets down, the closest to the goal; null when none does.</param>
public readonly record struct ReachCheck(bool Known, bool OnFoot, Vector3? Flight);

/// <summary>
/// Looks for a place to land near a goal no mount can land on, then to walk from (rules in <see cref="LandingSearch"/>).
/// The ground is the one of MappingTheRealm. Call <see cref="Update"/> every frame from <see cref="Start"/> until it is true.
/// </summary>
public sealed class LandingFinder(MappingTheRealmIpc mapping, IPluginLog log) : IDisposable
{
    /// <summary>Questions are cheap but asked on the game's own thread.</summary>
    private const int PlacesPerFrame = 8;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(12);

    /// <summary>The trip goes on meanwhile: too late, and the player is already on the way.</summary>
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(8);

    private readonly Stopwatch _clock = new();
    private readonly List<Vector3> _floors = [];
    private IReadOnlyList<Vector3> _places = [];
    private IReadOnlyList<Vector3> _nearest = [];
    private int _asked;
    private int _path;
    private bool _floorsDone;
    private Vector3 _goal;
    private VistaZone? _zone;
    private string _prefix = string.Empty;
    private Task<Vector3[]>? _query;
    private bool _isWalk;
    private Vector3 _here;
    private Vector3? _approach;
    private int _reachable;
    private List<(Task<Vector3[]> Path, Vector3 End, bool Fly)>? _checks;
    private CancellationTokenSource? _cancel;

    private readonly List<LandingPlace> _found = [];

    /// <summary>The player can fly to places around the vista, and all of them were looked at: none leads to it.</summary>
    public bool NoneLeads { get; private set; }

    /// <summary>The places to try in that order, once <see cref="Update"/> is true.</summary>
    public IReadOnlyList<LandingPlace> Found { get; private set; } = [];

    /// <summary>
    /// Can the player fly down to the goal (or walk there, when <paramref name="near"/>)? To call every frame until there
    /// is an answer; null while the ground of the zone is loading and while the paths are computed.
    /// </summary>
    public ReachCheck? CanReach(DriverGoal goal, Vector3 here, bool near)
    {
        if (_checks is null)
        {
            if (mapping.NearestGround(here, 5f, 5f) is null)
            {
                return null;
            }

            Stop();
            _cancel = new CancellationTokenSource();
            _clock.Restart();
            _checks = [];
            var floors = LandingSearch.Around(goal.Center, goal.Radius)
                .Select(p => mapping.NearestGround(p, 0.3f, 1f)).OfType<Vector3>()
                .Where(f => Vector3.Distance(f, goal.Center) <= goal.Radius).Distinct().ToList();
            foreach (var floor in floors)
            {
                Ask(floor, fly: true);
                if (near)
                {
                    Ask(floor, fly: false);
                }
            }
        }

        var late = _clock.Elapsed > CheckTimeout;
        var known = _checks.All(c => c.Path.IsCompleted);
        // Asked from the centre outwards, the walks first: the first one that arrives is the best.
        (Task<Vector3[]> Path, Vector3 End, bool Fly)? best = null;
        foreach (var check in _checks.OrderBy(c => c.Fly))
        {
            if (!check.Path.IsCompleted && !late)
            {
                return null;
            }

            if (check.Path.IsCompletedSuccessfully
                && (check.Fly ? LandingSearch.Arrives(check.Path.Result, check.End) : LandingSearch.Cost(check.Path.Result, check.End) is not null))
            {
                best = check;
                break;
            }
        }

        var answer = new ReachCheck(known || best is not null, best is { Fly: false }, best is { Fly: true } flight ? flight.End : null);
        log.Info(string.Create(CultureInfo.InvariantCulture,
            $"landing check at {goal.Center.X:0.0} {goal.Center.Y:0.0} {goal.Center.Z:0.0}: {(best is not { } found ? "no way" : $"{(found.Fly ? "a flight" : "a walk")} to {found.End.X:0.0} {found.End.Y:0.0} {found.End.Z:0.0}")}, {_checks.Count(c => c.Path.IsCompleted)} of {_checks.Count} ways computed in {_clock.Elapsed.TotalSeconds:0.00} s{(late ? " (time is up)" : string.Empty)}"));
        Stop();
        return answer;

        void Ask(Vector3 floor, bool fly)
        {
            if (mapping.FindPath(here, floor, fly, _cancel!.Token) is { } path)
            {
                _checks!.Add((path, floor, fly));
            }
        }
    }

    /// <param name="here">Where the flight starts.</param>
    public void Start(Vector3 here, Vector3 goal, Vector3? approach, VistaZone? zone, string logPrefix)
    {
        Stop();
        _here = here;
        _goal = goal;
        _approach = approach;
        _zone = zone;
        _prefix = logPrefix;
        _places = LandingSearch.Places(goal, approach);
        _nearest = [];
        _floors.Clear();
        _asked = _path = _reachable = 0;
        _floorsDone = false;
        _found.Clear();
        NoneLeads = false;
        Found = [];
        _cancel = new CancellationTokenSource();
        _clock.Restart();
    }

    public void Stop()
    {
        _cancel?.Cancel();
        _cancel?.Dispose();
        _cancel = null;
        _query = null;
        _checks = null;
    }

    public void Dispose() => Stop();

    public bool Update()
    {
        if (_cancel is not { } cancel)
        {
            return true;
        }

        if (_clock.Elapsed > Timeout)
        {
            return Finish("time is up");
        }

        if (!_floorsDone)
        {
            AskFloors();
            return false;
        }

        if (_query is { } query)
        {
            if (!query.IsCompleted)
            {
                return false;
            }

            _query = null;
            IReadOnlyList<Vector3> path = query.IsCompletedSuccessfully ? query.Result : [];
            if (!_isWalk && LandingSearch.Arrives(path, _nearest[_path]))
            {
                _reachable++;
                _isWalk = true;
                _query = mapping.FindPath(_nearest[_path], _goal, fly: false, cancel.Token);
                if (_query is not null)
                {
                    return false;
                }
            }
            else if (_isWalk)
            {
                Judge(_nearest[_path], path);
            }

            _path++;
        }

        // The places are only worth a look while they can get among the ones to try.
        var walks = _found.Where(f => !f.Beside).Select(f => f.Cost).Order().ToList();
        while (_path < _nearest.Count && walks.Count >= LandingSearch.MaxLandings
               && !LandingSearch.CanBeat(_nearest[_path], _goal, walks[LandingSearch.MaxLandings - 1]))
        {
            _path++;
        }

        if (_path >= _nearest.Count)
        {
            NoneLeads = _found.Count == 0 && _reachable > 0;
            return Finish("all looked at");
        }

        _isWalk = false;
        _query = mapping.FindPath(_here, _nearest[_path], fly: true, cancel.Token);
        if (_query is null)
        {
            _path++;
        }

        return false;
    }

    private void AskFloors()
    {
        for (var i = 0; i < PlacesPerFrame && _asked < _places.Count; i++, _asked++)
        {
            foreach (var above in LandingSearch.LookFrom)
            {
                if (mapping.Floor(_places[_asked] + new Vector3(0, above, 0), 0.5f) is { } floor
                    && !_floors.Contains(floor) && mapping.IsLandable(floor) == true)
                {
                    _floors.Add(floor);
                }
            }
        }

        if (_asked >= _places.Count)
        {
            _floorsDone = true;
            _nearest = LandingSearch.Nearest(_floors, _goal, _approach);
        }
    }

    private void Judge(Vector3 floor, IReadOnlyList<Vector3> path)
    {
        if (LandingSearch.Cost(path, _goal) is { } cost)
        {
            _found.Add(new LandingPlace(floor, cost, Beside: false));
        }
        else if (LandingSearch.IsBeside(_zone, floor))
        {
            _found.Add(new LandingPlace(floor, Vector3.Distance(floor, _goal), Beside: true));
        }
    }

    private bool Finish(string why)
    {
        Stop();
        Found = LandingSearch.Rank(_found, _approach);
        log.Info(string.Create(CultureInfo.InvariantCulture,
            $"{_prefix}: {_floors.Count} floors to land on around the vista, {_path} of {_nearest.Count} looked at, {_reachable} reachable in flight ({why}, {_clock.Elapsed.TotalSeconds:0.0} s): ")
            + (Found.Count == 0 ? "none leads to the vista"
                : string.Join("; ", Found.Select(p => string.Create(CultureInfo.InvariantCulture,
                    $"{p.Floor.X:0.0} {p.Floor.Y:0.0} {p.Floor.Z:0.0}, {(p.Beside ? "a few steps from the zone" : $"a walk of about {p.Cost:0}y")}")))));
        return true;
    }
}
