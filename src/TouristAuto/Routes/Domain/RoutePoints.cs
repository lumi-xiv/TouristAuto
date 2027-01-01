using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace TouristAuto.Routes;

/// <summary>
/// One point of a recorded route. <see cref="Jump"/>: jump when crossing it (a takeoff point). <see cref="Sprint"/>:
/// the jump was made sprinting (otherwise at the normal running speed). <see cref="Standing"/>: the jump was made
/// from standing still (forward and jump pressed together), much shorter than a running jump: the replay stops on
/// the takeoff point first (vista 35, 20/12/2026: 1.65y standing, 5.9y running). <see cref="RunUp"/> (yalms, 0: none):
/// the jump comes after a short run-up, in between: the replay stops on the takeoff point, faces the landing, runs
/// that far from where the player stopped, then jumps (vista 168, 21/12/2026: a 2.6y jump landed after 0.12y of
/// run-up, flew past the ledge after 0.18y). <see cref="Walk"/>: walk from this point to the next one instead of running,
/// to drop off a ledge onto something close (vista 124, 27/12/2026: running flew over the lantern).
/// </summary>
public sealed record RoutePoint(Vector3 At, bool Jump, bool Sprint = false, bool Standing = false, float RunUp = 0f, bool Walk = false);

/// <summary>
/// Remembers when the player last stood still: a frame with less than <c>stillStep</c> yalms of horizontal move
/// (running at any frame rate moves more). A step up or down in place is not a move.
/// </summary>
public sealed class Stillness(float stillStep = 0.01f)
{
    private Vector3? _last;
    private DateTime _stillAt = DateTime.MinValue;
    private Vector3 _stoodOn;

    public void Update(DateTime now, Vector3 position)
    {
        if (_last is { } last && new Vector2(position.X - last.X, position.Z - last.Z).Length() < stillStep)
        {
            _stillAt = now;
            _stoodOn = position;
        }

        _last = position;
    }

    public bool StillWithin(DateTime now, TimeSpan window) => now - _stillAt <= window;

    /// <summary>Where the player last stood still, if within <paramref name="window"/>.</summary>
    public Vector3? StoodOn(DateTime now, TimeSpan window) => StillWithin(now, window) ? _stoodOn : null;
}

/// <summary>
/// Records a route while the player does a jump puzzle by hand: a point every <c>minStep</c> yalms when
/// walking, the takeoff point of each jump (when the game's "jumping" state starts) and the landing point
/// (when it ends). The arc in the air is not recorded: the jump itself makes it.
/// Failed attempts erase themselves: back on the ground within <c>rewindReach</c> of an earlier point (older than
/// the last two), everything recorded after that point is dropped. A hard puzzle can take dozens of tries in one
/// recording, and only the path of the last good try is kept.
/// </summary>
public sealed class RouteRecorder(float minStep = 0.3f, float rewindReach = 0.5f)
{
    private readonly List<RoutePoint> _points = [];
    private Vector3 _last;
    private bool _wasJumping;

    /// <summary>The player's position on the last sample on the ground.</summary>
    private Vector3? _ground;

    private bool _walking;

    /// <summary>The longest move in one frame: about 0.12y at a run, 0.18y at a sprint, more at a lower frame rate (vista
    /// 195, 22/12/2026 04:05:59: 0.18y). A longer one is a hitch.</summary>
    private const float MaxFrameMove = 0.3f;

    public IReadOnlyList<RoutePoint> Points => _points;

    public int Jumps => _points.Count(p => p.Jump);

    /// <summary>The recording went somewhere: at least two points. A recording back at its start point (every try
    /// erased) is not a route and must not take the place of a recorded one (vista 9, 21/12/2026 21:20).</summary>
    public bool HasRoute => _points.Count >= 2;

    /// <summary>How many times a failed attempt was erased.</summary>
    public int Rewinds { get; private set; }

    public void Start(Vector3 position)
    {
        _points.Clear();
        _points.Add(new RoutePoint(position, false));
        _last = position;
        _ground = position;
        _wasJumping = false;
        Rewinds = 0;
    }

    /// <summary>Moved less than this from the spot stood on when the jump starts: a standing jump (forward and jump
    /// pressed together).</summary>
    public const float StandingMove = 0.02f;

    /// <summary>Moved more than this from the spot stood on: a running jump. Vista 263 has a jump that needs 0.31 to
    /// 0.36y of run-up (24/12/2026), the longest step of <see cref="RunUpSteps"/>.</summary>
    public const float RunUpMove = 0.38f;

    /// <summary>
    /// The run-up grows by steps, one per frame: measured at 50 fps up to 24/12/2026 (vistas 165, 168, 195 and 263), the
    /// jump is asked after 0.010-0.017, 0.030-0.043, 0.063-0.093, 0.107-0.136, 0.166-0.199 or 0.236-0.277y (3 tries out
    /// of more than 500 fell in between), and starts a frame later. A run-up set inside one of these ranges gives two
    /// different jumps from one try to the next, so each step has one value to set, in the gap before its range. Step 1
    /// leaves no room below 0.01y, the smallest value a route file holds: the replay rarely slips to step 2. At other
    /// frame rates the steps differ (not measured).
    /// </summary>
    private static readonly (float MeasuredUpTo, float Set)[] RunUpSteps =
    [
        (0.052f, 0.01f),
        (0.095f, 0.02f),
        (0.150f, 0.05f),
        (0.205f, 0.10f),
        (0.290f, 0.15f),
        (float.PositiveInfinity, 0.22f),
    ];

    /// <summary>The run-up to set for a jump that started <paramref name="measured"/> yalms from the spot stood on, so
    /// that the replay jumps on the same frame (see <see cref="RunUpSteps"/>).</summary>
    public static float RunUpToSet(float measured) => Array.Find(RunUpSteps, step => measured <= step.MeasuredUpTo).Set;

    /// <param name="stillFrom">Where the player last stood still, if lately: how far the jump starts from it tells a
    /// standing jump, a short run-up and a running jump apart (<paramref name="standing"/> is then not used).</param>
    /// <param name="walking">The game's walk mode is on.</param>
    public void Sample(Vector3 position, bool jumping, bool sprinting = false, bool standing = false, Vector3? stillFrom = null, bool walking = false)
    {
        _walking = walking;
        if (jumping && !_wasJumping)
        {
            // Running, the jump is taken where the player last stood on the ground: the game shows it a frame after
            // the key, already past the edge of a jump made at the very edge (vista 195, 22/12/2026 03:51:11).
            var ground = _ground is { } g && Vector3.Distance(g, position) <= MaxFrameMove ? g : position;
            var takeoff = new RoutePoint(standing ? position : ground, true, sprinting, standing);
            if (stillFrom is { } from)
            {
                var moved = new Vector2(position.X - from.X, position.Z - from.Z).Length();
                takeoff = moved < StandingMove ? new RoutePoint(position, true, Standing: true)
                    : moved <= RunUpMove ? new RoutePoint(from, true, RunUp: RunUpToSet(moved)) // the replay stops on it, then runs
                    : new RoutePoint(ground, true, sprinting);
            }

            if (_points.Count > 1 && !_points[^1].Jump && _points[^1].At == takeoff.At)
            {
                _points.RemoveAt(_points.Count - 1); // the walking point on the takeoff: the takeoff takes its place
            }

            Add(takeoff);
            _wasJumping = true;
            return;
        }

        if (jumping)
        {
            return;
        }

        _ground = position;
        if (_wasJumping)
        {
            _wasJumping = false;
            Add(new RoutePoint(position, false));
            return;
        }

        if (Rewind(position))
        {
            return;
        }

        if (Vector3.Distance(position, _last) >= minStep)
        {
            Add(new RoutePoint(position, false));
        }
    }

    private bool Rewind(Vector3 position)
    {
        for (var i = 0; i < _points.Count - 2; i++)
        {
            if (Vector3.Distance(position, _points[i].At) > rewindReach)
            {
                continue;
            }

            _points.RemoveRange(i + 1, _points.Count - i - 1);
            // The jump from here failed: it is a plain point again, the next try records its own takeoff.
            _points[i] = _points[i] with { Jump = false, Sprint = false, Standing = false, RunUp = 0f, Walk = false };
            _last = _points[i].At;
            Rewinds++;
            return true;
        }

        return false;
    }

    private void Add(RoutePoint point)
    {
        if (_walking && _points.Count > 0)
        {
            _points[^1] = _points[^1] with { Walk = true };
        }

        _points.Add(point);
        _last = point.At;
    }
}

/// <summary>
/// A route is replayed leg by leg: each leg given to vnavmesh ends at the landing of its jump, so that vnavmesh
/// stops there instead of running past the next takeoff point while the game still shows the landing as a jump
/// (vista 35, 20/12/2026 16:42: the takeoff was 0.2y after the landing, the player ran off the box).
/// </summary>
public static class RouteLegs
{
    /// <summary>Index of the last point of the leg starting at <paramref name="from"/>: the point after its first
    /// takeoff (its landing), the takeoff itself for a jump made from standing still (the player stops there, see
    /// <see cref="JumpWaypoints"/>) or after a short run-up (the player stops there, then runs), or the end of the
    /// route.</summary>
    public static int End(IReadOnlyList<RoutePoint> route, int from)
    {
        for (var k = from; k < route.Count; k++)
        {
            if (route[k].Jump)
            {
                return (route[k].Standing || IsRunUpTakeoff(route, k)) && k > from ? k : Math.Min(k + 1, route.Count - 1);
            }
        }

        return route.Count - 1;
    }

    /// <summary>With <paramref name="reached"/> points reached, the way to the next one is walked, not run.</summary>
    public static bool IsWalked(IReadOnlyList<RoutePoint> route, int reached) =>
        reached > 0 && reached < route.Count && route[reached - 1].Walk;

    /// <summary>Point <paramref name="i"/> is the takeoff of a jump after a short run-up.</summary>
    public static bool IsRunUpTakeoff(IReadOnlyList<RoutePoint> route, int i) =>
        i >= 0 && i < route.Count && route[i].Jump && route[i].RunUp > 0;

    /// <summary>
    /// The points vnavmesh walks for the leg starting at <paramref name="from"/>, plus one point
    /// <paramref name="overrun"/> yalms past the landing in the direction of the jump: vnavmesh lets go of the
    /// movement when the last point is within its tolerance, and a player keeps the key down until touching down.
    /// The next leg replaces this one on landing, so the extra point is never walked to on the ground.
    /// </summary>
    public static List<Vector3> Waypoints(IReadOnlyList<RoutePoint> route, int from, float overrun = 0.5f)
    {
        var end = End(route, from);
        var waypoints = route.Skip(from).Take(end - from + 1).Select(p => p.At).ToList();
        if (end > from && route[end - 1].Jump && !route[end].Jump)
        {
            AddOverrun(waypoints, route, end, overrun);
        }

        return waypoints;
    }

    /// <summary>
    /// <see cref="Waypoints"/> for the leg starting at landing point <paramref name="from"/>, without the points the
    /// player already passed on landing (vista 168, 21/12/2026 23:35:39: landed 0.69y past its landing, vnavmesh turned
    /// back to it while the next jump fired, straight back). Skipped: the walking points behind the player on the way to
    /// the next point at least <see cref="RoutePlayer.MinJumpLength"/> away, and a running takeoff the route player
    /// jumps from at once (within <paramref name="reach"/> and crossed). A standing or run-up takeoff is never skipped.
    /// </summary>
    public static List<Vector3> WaypointsAfterLanding(IReadOnlyList<RoutePoint> route, int from, Vector3 landed, float reach) =>
        Waypoints(route, from).Skip(PassedOnLanding(route, from, landed, reach)).ToList();

    /// <summary>How many points of the leg starting at landing point <paramref name="from"/> the player landed past
    /// (see <see cref="WaypointsAfterLanding"/>): walking points, then at most a running takeoff it jumps from at once.</summary>
    public static int PassedOnLanding(IReadOnlyList<RoutePoint> route, int from, Vector3 landed, float reach)
    {
        var end = End(route, from);
        var skip = 0;
        for (var i = from; i < end; i++) // the leg's last point is always walked to
        {
            var point = route[i];
            if (point.Jump)
            {
                var jumpsNow = !point.Standing && point.RunUp <= 0
                               && RoutePlayer.InReach(landed, point.At, reach)
                               && (Ground(point.At, route[i + 1].At).Length() < RoutePlayer.MinJumpLength
                                   || Vector2.Dot(Ground(point.At, landed), Ground(point.At, route[i + 1].At)) >= 0);
                skip += jumpsNow ? 1 : 0;
                break; // nothing past a takeoff is skipped
            }

            // The direction of the way on: towards the next point far enough for a direction (recorded points a few
            // centimetres apart point anywhere).
            var next = -1;
            for (var k = i + 1; k <= end; k++)
            {
                if (Ground(point.At, route[k].At).Length() >= RoutePlayer.MinJumpLength)
                {
                    next = k;
                    break;
                }
            }

            if (next < 0 || Vector2.Dot(Ground(point.At, landed), Ground(point.At, route[next].At)) < 0)
            {
                break;
            }

            skip++;
        }

        return skip;
    }

    /// <summary>
    /// The lowest height the route walks to from landing point <paramref name="landing"/> up to the next takeoff
    /// (included): a jump down onto a slope lands anywhere on the way down, lower than the recorded landing when the
    /// jump goes further (vista 195, 22/12/2026 03:54:20: 2.35y under it, on the roof the route walks down).
    /// </summary>
    public static float LowestWalked(IReadOnlyList<RoutePoint> route, int landing)
    {
        var lowest = route[landing].At.Y;
        for (var k = landing; k < route.Count; k++)
        {
            lowest = Math.Min(lowest, route[k].At.Y);
            if (route[k].Jump)
            {
                break;
            }
        }

        return lowest;
    }

    private static Vector2 Ground(Vector3 from, Vector3 to) => new(to.X - from.X, to.Z - from.Z);

    /// <summary>
    /// What vnavmesh walks during a jump made from standing still at takeoff point <paramref name="takeoff"/>: sent
    /// with the jump itself (forward and jump pressed together), up to the landing and a little past it.
    /// </summary>
    public static List<Vector3> JumpWaypoints(IReadOnlyList<RoutePoint> route, int takeoff, float overrun = 0.5f)
    {
        if (takeoff + 1 >= route.Count)
        {
            return [route[takeoff].At];
        }

        var waypoints = new List<Vector3> { route[takeoff + 1].At };
        if (!route[takeoff + 1].Jump)
        {
            AddOverrun(waypoints, route, takeoff + 1, overrun);
        }

        return waypoints;
    }

    /// <summary>How close MappingTheRealm comes to a point when it answers for vnavmesh: fixed in its code, and it has
    /// no <c>Path.SetTolerance</c> to ask for less.</summary>
    public const float FixedTolerance = 0.25f;

    /// <summary>
    /// The same points, the last one moved on along the way to it, for a walk that stops <see cref="FixedTolerance"/>
    /// short of it instead of <paramref name="asked"/>: the player then stops as close to the real point as asked.
    /// </summary>
    /// <param name="player">Where the player is: the way to the last point starts there when no other point tells it.</param>
    public static List<Vector3> AimPastStop(IReadOnlyList<Vector3> waypoints, Vector3 player, float asked)
    {
        var aimed = waypoints.ToList();
        if (aimed.Count == 0)
        {
            return aimed;
        }

        // A point closer to the stop than the tolerance is passed from afar: the way comes from the one before it.
        var stop = aimed[^1];
        var from = player;
        for (var i = aimed.Count - 2; i >= 0; i--)
        {
            if (Ground(aimed[i], stop).Length() > FixedTolerance)
            {
                from = aimed[i];
                break;
            }
        }

        var way = Ground(from, stop);
        if (way.Length() < 0.01f)
        {
            return aimed; // already on it: no way to speak of
        }

        var past = Vector2.Normalize(way) * (FixedTolerance - asked);
        aimed[^1] = new Vector3(stop.X + past.X, stop.Y, stop.Z + past.Y);
        return aimed;
    }

    private static void AddOverrun(List<Vector3> waypoints, IReadOnlyList<RoutePoint> route, int landingIndex, float overrun)
    {
        var landing = route[landingIndex].At;
        var takeoff = route[landingIndex - 1].At;
        var jump = new Vector2(landing.X - takeoff.X, landing.Z - takeoff.Z);
        if (jump.Length() >= RoutePlayer.MinJumpLength)
        {
            var past = Vector2.Normalize(jump) * overrun;
            waypoints.Add(new Vector3(landing.X + past.X, landing.Y, landing.Z + past.Y));
        }
    }
}

public enum RouteAction
{
    None,
    Jump,
    Done,
    Fell,

    /// <summary>The player stands still on the takeoff of a jump after a short run-up: face the landing and run.</summary>
    RunUp,
}

/// <summary>
/// Replays a recorded route while vnavmesh walks the player through its points: says when to jump (on reaching
/// a takeoff point, never after a delay: the game's walk/jog/run speeds vary), when the route is done, and when
/// the player fell below the last level reached.
/// </summary>
/// <param name="start">Index of the point the replay starts from, the player standing on it ("replay from here"):
/// the points before count as reached.</param>
public sealed class RoutePlayer(IReadOnlyList<RoutePoint> route, float reach = 0.5f, float fallMargin = 0.8f, int start = 0)
{
    /// <summary>How many points ahead a missed walking point may be skipped (never past a takeoff point).</summary>
    private const int Lookahead = 3;

    private float _floorY = start < route.Count ? route[start].At.Y : 0f;

    /// <summary>A jump was asked for and the game has not shown it yet (it takes a frame or two).</summary>
    private bool _jumpAsked;

    /// <summary>The jump is in the air: on landing, the level to compare with is the planned landing point's.</summary>
    private bool _inAir;

    private float _landingY;

    /// <summary>Number of route points reached so far.</summary>
    public int Reached { get; private set; } = start;

    /// <summary>The run-up of the coming jump has started: the player stopped on its takeoff point.</summary>
    public bool RunUpGo => RunUpFrom is not null;

    /// <summary>Where the player stood still when the run-up started: the run-up is measured from there.</summary>
    public Vector3? RunUpFrom { get; private set; }

    /// <summary>The next takeoff point still to come (its pace tells whether to sprint), or null.</summary>
    public RoutePoint? NextTakeoff
    {
        get
        {
            for (var k = Reached; k < route.Count; k++)
            {
                if (route[k].Jump)
                {
                    return route[k];
                }
            }

            return null;
        }
    }

    /// <param name="blocked">The player has stopped moving although vnavmesh still walks the route: pushed against
    /// the wall a jump climbs, it can stop a few centimetres short of a takeoff point recorded against that wall.</param>
    public RouteAction Update(Vector3 position, bool jumping, bool blocked = false)
    {
        _step = _previous is { } previous ? new Vector2(position.X - previous.X, position.Z - previous.Z) : Vector2.Zero;
        _previous = position;

        if (Reached >= route.Count)
        {
            if (jumping)
            {
                return RouteAction.None; // done once landed (vista 35, 17:41:02)
            }

            if (_inAir)
            {
                // The last points were passed in the air: the landing tells whether the jump made it (vista 35,
                // 21/12/2026 21:10:05: landed 2y lower, past the end).
                _inAir = false;
                _floorY = _landingY;
            }

            return position.Y < _floorY - fallMargin ? RouteAction.Fell : RouteAction.Done;
        }

        if (_jumpAsked && jumping)
        {
            _jumpAsked = false;
            _inAir = true;
        }

        if (RunUpFrom is null && !jumping && blocked)
        {
            // The run-up takeoff may come after walking points the leg skipped, passed on landing (vista 168,
            // 22/12/2026 01:19:06: landed 0.39y past its landing point, right on the run-up takeoff after it).
            for (var k = Reached; k < route.Count && k < Reached + Lookahead; k++)
            {
                if (RouteLegs.IsRunUpTakeoff(route, k) && InReach(position, route[k].At, reach))
                {
                    Reached = k;
                    _floorY = route[k].At.Y;
                    RunUpFrom = position;
                    return RouteAction.RunUp;
                }

                if (route[k].Jump)
                {
                    break; // a takeoff point cannot be skipped
                }
            }
        }

        var action = RouteAction.None;
        for (var k = Reached; k < route.Count && k < Reached + Lookahead; k++)
        {
            var point = route[k];
            if (point.Jump && jumping)
            {
                break; // no jump from the air: wait for the landing, then take off
            }

            bool takeOff;
            if (RouteLegs.IsRunUpTakeoff(route, k))
            {
                // Stop on it first, then run the run-up from where the player stopped (vnavmesh stops within 0.1y of
                // the point, more than the run-up's margin). Standing still there is on purpose, not being blocked
                // short of the takeoff (vista 168, 21/12/2026 23:24:26: jumped in place, without run-up).
                if (RunUpFrom is not { } runFrom)
                {
                    break;
                }

                takeOff = new Vector2(position.X - runFrom.X, position.Z - runFrom.Z).Length() >= point.RunUp;
            }
            else
            {
                // A standing jump waits for the player to stop, on the start point too: the trip may end beside it and
                // walk there (vista 35, 23/12/2026 22:14:36: jumped while walking, 90 degrees off, and fell).
                takeOff = InReach(position, point.At, reach)
                          && (!point.Jump || blocked || (!point.Standing && Crossed(k, position)));
            }

            if (takeOff)
            {
                Reached = k + 1;
                if (!jumping)
                {
                    // A point passed in the air says nothing of the level the jump lands on (vista 35, 17:41:58).
                    // Walking on to a lower point is going down, not falling (vista 168, 22/12/2026 00:01:05: down a
                    // roof from its ridge, 1.3y lower).
                    _floorY = !point.Jump && k + 1 < route.Count ? Math.Min(point.At.Y, route[k + 1].At.Y) : point.At.Y;
                    _inAir = false;
                }

                _jumpAsked = point.Jump;
                RunUpFrom = null;

                if (point.Jump)
                {
                    _landingY = k + 1 < route.Count ? RouteLegs.LowestWalked(route, k + 1) : point.At.Y;
                }
                action = point.Jump ? RouteAction.Jump : RouteAction.None;
                break;
            }

            if (point.Jump)
            {
                break; // a takeoff point cannot be skipped
            }
        }

        if (action == RouteAction.None && !jumping && !_jumpAsked)
        {
            if (_inAir)
            {
                // Landed: a jump down lands lower than its takeoff, and rarely right on the recorded point.
                _inAir = false;
                _floorY = _landingY;

                // Landed further than the points looked ahead: they count as reached, as vnavmesh no longer walks to
                // them, up to the next takeoff (vista 195, 22/12/2026 03:54:20: landed past 9 points down a slope).
                for (var passed = RouteLegs.PassedOnLanding(route, Reached, position, reach);
                     passed > 0 && Reached < route.Count && !route[Reached].Jump;
                     passed--)
                {
                    Reached++;
                }
            }

            // Walking on to a lower point (not jumping to it) goes down to its level, even off a ledge (vista 168,
            // 22/12/2026 00:38: landed on point 92, walked off its ledge down to point 93, 1.7y lower).
            var floor = Reached > 0 && Reached < route.Count && !route[Reached - 1].Jump
                ? Math.Min(_floorY, route[Reached].At.Y)
                : _floorY;
            if (position.Y < floor - fallMargin)
            {
                return RouteAction.Fell;
            }
        }

        return action == RouteAction.None && Reached >= route.Count && !jumping ? RouteAction.Done : action;
    }

    /// <summary>
    /// The player has reached the takeoff point <paramref name="k"/> in the direction of the jump (towards the landing
    /// point, on the ground plane). Jumping as soon as it is in reach would take off up to <c>reach</c> yalms early,
    /// and the hard jumps are made from the very edge. A jump straight up has no direction: reaching the point is enough.
    /// </summary>
    private bool Crossed(int k, Vector3 position)
    {
        if (k + 1 >= route.Count)
        {
            return true;
        }

        var takeoff = route[k].At;
        var direction = new Vector2(route[k + 1].At.X - takeoff.X, route[k + 1].At.Z - takeoff.Z);
        if (direction.Length() < MinJumpLength)
        {
            return true;
        }

        // Crossed by the next step at the pace of the last one: the edge may be a single frame past the takeoff (vista
        // 168, 22/12/2026 01:37:53: short of it one frame, off the edge 0.12y past it the next). Frames are not all
        // alike: half a step more (vista 195, 04:16:14: 0.14y short after a 0.12y step, off the edge the next).
        var from = new Vector2(position.X - takeoff.X, position.Z - takeoff.Z);
        var ahead = _step * StepMargin;
        var step = ahead.Length() > MaxAhead ? Vector2.Normalize(ahead) * MaxAhead : ahead;
        return Vector2.Dot(from + step, direction) >= 0;
    }

    /// <summary>The next step is counted as this many times the last one: a frame may last longer than the one before.</summary>
    private const float StepMargin = 1.5f;

    /// <summary>The farthest ahead counted: a frame at a run is about 0.12y, at a sprint 0.18y; a longer move (a hitch)
    /// is capped, never jumping as early as 0.3y (vista 195: a fall).</summary>
    private const float MaxAhead = 0.2f;

    /// <summary>The player's last move on the ground plane, between the two last updates.</summary>
    private Vector2 _step;

    private Vector3? _previous;

    /// <summary>A jump shorter than this on the ground plane is a jump straight up.</summary>
    internal const float MinJumpLength = 0.3f;

    /// <summary>How far above or below a point the player may pass and still be on it: well under the 1.7y a jump
    /// climbs, so never a point of the level above or below.</summary>
    internal const float HeightReach = 0.8f;

    /// <summary>
    /// The player is on point <paramref name="at"/>: within <paramref name="reach"/> on the ground plane, and within
    /// <see cref="HeightReach"/> in height. Not a sphere: a point recorded above the slope the player walks is passed
    /// below it (vista 168, 22/12/2026 00:09: 0.03y from the takeoff on the ground plane, 0.33y below, then lower).
    /// </summary>
    internal static bool InReach(Vector3 position, Vector3 at, float reach) =>
        new Vector2(position.X - at.X, position.Z - at.Z).Length() <= reach && Math.Abs(position.Y - at.Y) <= HeightReach;
}

public enum JumpStatus
{
    Waiting,
    Retry,
    Started,
    Failed,
}

/// <summary>
/// A jump asked for is only done once the game shows it. The game can accept the action and still drop it (right
/// after dismounting, vista 35 on 20/12/2026): ask again every <c>retryEvery</c> until it starts, give up after
/// <c>giveUpAfter</c>.
/// </summary>
public sealed class JumpRequest(double retryEveryMs = 300, double giveUpAfterMs = 1500)
{
    private System.DateTime? _since;
    private System.DateTime _lastTry;

    public bool Pending => _since is not null;

    public void Ask(System.DateTime now)
    {
        _since = now;
        _lastTry = now;
    }

    public JumpStatus Update(System.DateTime now, bool jumping)
    {
        if (_since is not { } since)
        {
            return JumpStatus.Started;
        }

        if (jumping)
        {
            _since = null;
            return JumpStatus.Started;
        }

        if ((now - since).TotalMilliseconds > giveUpAfterMs)
        {
            _since = null;
            return JumpStatus.Failed;
        }

        if ((now - _lastTry).TotalMilliseconds >= retryEveryMs)
        {
            _lastTry = now;
            return JumpStatus.Retry;
        }

        return JumpStatus.Waiting;
    }
}

/// <summary>
/// Which way a jump goes, in the game's rotation (radians, 0 facing +Z, pi/2 facing +X). A jump made from standing
/// still goes where the player faces: the replay turns the player towards the landing first (vista 9, 21/12/2026
/// 21:23:09: taken about 80 degrees off, it went straight up a 1.8y ledge and fell back).
/// </summary>
public static class JumpFacing
{
    public static float Heading(Vector3 from, Vector3 to) => MathF.Atan2(to.X - from.X, to.Z - from.Z);

    /// <summary>How far (degrees, 0 to 180) a player facing <paramref name="rotation"/> is from the jump direction.</summary>
    public static float DegreesOff(float rotation, Vector3 from, Vector3 to)
    {
        var off = MathF.Abs(Heading(from, to) - rotation) % (2 * MathF.PI);
        if (off > MathF.PI)
        {
            off = 2 * MathF.PI - off;
        }

        return off * 180f / MathF.PI;
    }
}
