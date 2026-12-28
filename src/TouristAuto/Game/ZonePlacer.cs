using System;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using TouristAuto.Domain;

namespace TouristAuto.Game;

public enum PlaceState
{
    Idle,
    Working,

    /// <summary>The feet are in the zone.</summary>
    InZone,

    /// <summary>No place of the zone can be walked to from here in a few steps.</summary>
    NoGround,

    /// <summary>Such a place exists, the player did not get there.</summary>
    NotReached,
}

/// <summary>
/// Puts the feet of the player in the zone of the vista after the trip, a few steps at most (rules in
/// <see cref="ZoneSpot"/>). Call <see cref="Update"/> every frame from <see cref="Start"/> until it is no longer
/// <see cref="PlaceState.Working"/>.
/// </summary>
public sealed class ZonePlacer(IObjectTable objects, ICondition condition, IPluginLog log, VnavIpc vnav)
{
    private const int MaxWalks = 2;

    /// <summary>vnavmesh lets go this far from the place.</summary>
    private const float Tolerance = 0.1f;

    private const float StillMove = 0.02f;
    private static readonly TimeSpan StillFor = TimeSpan.FromSeconds(0.3);

    /// <summary>A player who never stands still (carried by a lift) is judged as they are.</summary>
    private static readonly TimeSpan StillTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan WalkTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan WalkGrace = TimeSpan.FromSeconds(0.2);

    /// <summary>Walking on the spot: against a step to jump on, or against something in the way.</summary>
    private static readonly TimeSpan StallAfter = TimeSpan.FromSeconds(0.6);
    private const float StallMove = 0.05f;

    /// <summary>Less than this is walked up without a jump.</summary>
    private const float JumpableStep = 0.1f;

    private VistaZone? _zone;
    private string _prefix = string.Empty;
    private int _walks;
    private bool _walking;
    private bool _jumped;
    private Vector3? _spot;
    private float? _savedTolerance;
    private DateTime _since;
    private Vector3 _stillAt;
    private DateTime _stillSince;

    public PlaceState State { get; private set; }

    /// <param name="logPrefix">Start of every log line, "#035" for a vista.</param>
    public void Start(VistaZone zone, string logPrefix)
    {
        Stop();
        _zone = zone;
        _prefix = logPrefix;
        _walks = 0;
        _spot = null;
        Wait();
        State = PlaceState.Working;
    }

    /// <summary>Stops the walk, if one is going on, and gives vnavmesh its tolerance back.</summary>
    public void Stop()
    {
        EndWalk();
        State = PlaceState.Idle;
    }

    public PlaceState Update()
    {
        if (State != PlaceState.Working || _zone is not { } zone || objects.LocalPlayer?.Position is not { } feet)
        {
            return State;
        }

        var now = DateTime.UtcNow;
        if (_walking)
        {
            if (now - _since < WalkGrace || (vnav.IsPathRunning() && now - _since < WalkTimeout && !IsBlocked(feet, now)))
            {
                return State;
            }

            EndWalk();
            Wait();
            return State;
        }

        if (condition[ConditionFlag.Jumping] || Vector3.Distance(feet, _stillAt) > StillMove)
        {
            _stillAt = feet;
            _stillSince = now;
        }

        if (now - _stillSince >= StillFor || now - _since > StillTimeout)
        {
            State = Judge(zone, feet);
        }

        return State;
    }

    /// <summary>Jumps once at a step; true when there is nothing more to do.</summary>
    private bool IsBlocked(Vector3 feet, DateTime now)
    {
        if (condition[ConditionFlag.Jumping] || Vector3.Distance(feet, _stillAt) > StallMove)
        {
            _stillAt = feet;
            _stillSince = now;
        }

        if (now - _stillSince < StallAfter)
        {
            return false;
        }

        if (_jumped || _spot is not { } spot || spot.Y - feet.Y < JumpableStep)
        {
            log.Info($"{_prefix}: blocked on the way to the zone");
            return true;
        }

        log.Info(string.Create(CultureInfo.InvariantCulture, $"{_prefix}: jumping on a step, {spot.Y - feet.Y:0.00}y higher"));
        GameActions.UseGeneral(GameActions.Jump);
        _jumped = true;
        _stillSince = now;
        return false;
    }

    private PlaceState Judge(VistaZone zone, Vector3 feet)
    {
        var margin = zone.Margin(feet);
        // The ground is there to check the probe against the feet: the choice of a place depends on it.
        log.Info(string.Create(CultureInfo.InvariantCulture,
            $"{_prefix}: feet at {feet.X:0.000} {feet.Y:0.000} {feet.Z:0.000}, {(zone.Problem(feet) is { } problem ? $"outside the zone ({problem})" : $"in the zone, {margin:0.00}y from its edge")}, ")
            + GroundProbe.Describe(feet));
        if (margin >= ZoneSpot.SafeMargin)
        {
            return PlaceState.InZone;
        }

        if (_walks >= MaxWalks)
        {
            return margin >= 0 ? PlaceState.InZone : PlaceState.NotReached;
        }

        var clock = Stopwatch.StartNew();
        var spot = ZoneSpot.Choose(zone, feet, at => GroundProbe.HeightAt(at, feet.Y), _spot);
        var took = clock.Elapsed.TotalMilliseconds;
        if (spot is not { } place || (margin >= 0 && zone.Margin(place) <= margin))
        {
            log.Info(string.Create(CultureInfo.InvariantCulture, $"{_prefix}: no better place in the zone within reach ({took:0.0} ms)"));
            if (margin < 0)
            {
                log.Info($"{_prefix}: {GroundProbe.Survey(zone, feet)}");
            }

            return margin >= 0 ? PlaceState.InZone : _walks > 0 ? PlaceState.NotReached : PlaceState.NoGround;
        }

        _walks++;
        _spot = place;
        _savedTolerance = vnav.GetTolerance();
        vnav.SetTolerance(Tolerance);
        if (!vnav.MoveAlong([place]))
        {
            log.Info($"{_prefix}: {vnav.LastError ?? "vnavmesh refused the steps to the zone."}");
            EndWalk();
            return margin >= 0 ? PlaceState.InZone : PlaceState.NotReached;
        }

        log.Info(string.Create(CultureInfo.InvariantCulture,
            $"{_prefix}: {SpotCheck.Horizontal(place, feet):0.00}y to walk to {place.X:0.000} {place.Y:0.000} {place.Z:0.000}, {zone.Margin(place):0.00}y inside (try {_walks}, {took:0.0} ms), turning {Turn(place - feet):0} degrees"));
        _walking = true;
        _jumped = false;
        Wait();
        return PlaceState.Working;
    }

    /// <summary>Degrees between where the player looks and that direction.</summary>
    private float Turn(Vector3 direction)
    {
        var turn = MathF.Atan2(direction.X, direction.Z) - (objects.LocalPlayer?.Rotation ?? 0);
        return float.RadiansToDegrees(float.Abs(MathF.IEEERemainder(turn, MathF.Tau)));
    }

    private void Wait()
    {
        _since = _stillSince = DateTime.UtcNow;
        _stillAt = objects.LocalPlayer?.Position ?? default;
    }

    private void EndWalk()
    {
        if (_walking)
        {
            vnav.Stop();
            _walking = false;
        }

        if (_savedTolerance is { } tolerance)
        {
            vnav.SetTolerance(tolerance);
            _savedTolerance = null;
        }
    }
}
