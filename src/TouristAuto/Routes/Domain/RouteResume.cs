using System;
using System.Collections.Generic;
using System.Numerics;

namespace TouristAuto.Routes;

/// <summary>Where to take a route up again after a fall: a point already reached, that can be walked to, and that the
/// replay can start from standing still.</summary>
public static class RouteResume
{
    /// <summary>This close to a point, the replay can start from it (same rule as "Replay from here").</summary>
    public const float StandingOn = 1f;

    /// <summary>How far a point may be from the walkable ground known to vnavmesh, on the ground plane (in height:
    /// <see cref="RoutePlayer.HeightReach"/>).</summary>
    public const float MeshReach = 0.5f;

    /// <summary>Longest walk back to a point; farther, the trip back to the start is as good.</summary>
    public const float MaxWalk = 60f;

    /// <summary>A step, not a ledge: the player goes over it walking.</summary>
    private const float SameLevel = 0.3f;

    private const float MaxFlat = 30f;
    private const float MaxHeight = 10f;

    /// <summary>Room to walk before a running jump: 0.22y gives full speed, the rest is a margin.</summary>
    private const float RoomToRun = 1f;

    /// <summary>
    /// The replay can start from this point standing still: the player stops there anyway, or has room to get up to
    /// speed before the next running jump. The first point always is: every full try starts there.
    /// </summary>
    public static bool CanStartFrom(IReadOnlyList<RoutePoint> route, int index)
    {
        if (index == 0)
        {
            return true;
        }

        var room = 0f;
        for (var k = index; k < route.Count; k++)
        {
            if (k > index)
            {
                room += Flat(route[k - 1].At, route[k].At);
            }

            if (route[k].Jump)
            {
                return route[k].Standing || RouteLegs.IsRunUpTakeoff(route, k) || room >= RoomToRun;
            }
        }

        return true; // no jump left
    }

    /// <summary>The points worth trying, the farthest along the route first: already reached, good to start from, and
    /// near the player.</summary>
    /// <param name="reached">Number of points reached before the fall: never farther, no part of the route is skipped.</param>
    public static IReadOnlyList<int> Candidates(IReadOnlyList<RoutePoint> route, int reached, Vector3 position)
    {
        var candidates = new List<int>();
        for (var k = Math.Min(reached, route.Count) - 1; k >= 0; k--)
        {
            var at = route[k].At;
            if (Flat(at, position) <= MaxFlat && Math.Abs(at.Y - position.Y) <= MaxHeight && CanStartFrom(route, k))
            {
                candidates.Add(k);
            }
        }

        return candidates;
    }

    /// <summary>The player stands on the point, close enough to start from it.</summary>
    public static bool IsOn(Vector3 position, Vector3 point) => RoutePlayer.InReach(position, point, StandingOn);

    /// <summary>The player already stands on the point, no walk needed: not at the foot of the ledge it is on.</summary>
    public static bool IsAlreadyOn(Vector3 position, Vector3 point) =>
        IsOn(position, point) && Math.Abs(position.Y - point.Y) <= SameLevel;

    /// <summary>
    /// Why a path computed by vnavmesh does not lead to the point, or null when it does. A path to a place that cannot
    /// be reached stops as near as it can, and vnavmesh adds the place asked for at the end all the same
    /// (NavmeshQuery.PathfindMesh): the point before the last one tells where the path really ends.
    /// </summary>
    public static string? PathProblem(IReadOnlyList<Vector3> path, Vector3 from, Vector3 to)
    {
        if (path.Count < 2)
        {
            return "no path";
        }

        if (!RoutePlayer.InReach(path[0], from, MeshReach))
        {
            return "path not from the player";
        }

        if (!RoutePlayer.InReach(path[^2], to, MeshReach))
        {
            return "unreachable";
        }

        for (var i = 1; i < path.Count - 1; i++)
        {
            // Not a slope: a link of the mesh (an NPC that takes the player up, for one).
            var height = Math.Abs(path[i].Y - path[i - 1].Y);
            if (height > 1f && height > 2 * Flat(path[i], path[i - 1]))
            {
                return "not walkable";
            }
        }

        return Length(path) > MaxWalk ? "too far on foot" : null;
    }

    public static float Length(IReadOnlyList<Vector3> path)
    {
        var length = 0f;
        for (var i = 1; i < path.Count; i++)
        {
            length += Vector3.Distance(path[i - 1], path[i]);
        }

        return length;
    }

    /// <summary>The takeoff of the jump the route failed at: the last one reached. Points after it may count as reached
    /// too, passed in the air. Null before the first jump.</summary>
    public static Vector3? LastTakeoff(IReadOnlyList<RoutePoint> route, int reached)
    {
        for (var k = Math.Min(reached, route.Count) - 1; k >= 0; k--)
        {
            if (route[k].Jump)
            {
                return route[k].At;
            }
        }

        return null;
    }

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
}

public enum RetryPlan
{
    /// <summary>No retry left.</summary>
    GiveUp,

    /// <summary>Go on from the farthest point that can be walked to.</summary>
    Nearest,

    /// <summary>Do the whole route again.</summary>
    FromStart,
}

/// <summary>
/// The retries of one trip. A second failure at the same jump goes back to the start: a jump depends on where the one
/// before landed (vistas 263 and 300), and the routes were checked from their first point.
/// </summary>
public sealed class RetryBudget(int max = 3)
{
    private readonly List<Vector3?> _failedAt = [];

    public int Used { get; private set; }
    public int Max => max;

    /// <param name="takeoff">Where the failed jump takes off (see <see cref="RouteResume.LastTakeoff"/>): a place, not a
    /// point number, as a trip back may play a shorter route (vista 195 without the jumps of 168).</param>
    public RetryPlan Next(Vector3? takeoff)
    {
        if (Used >= max)
        {
            return RetryPlan.GiveUp;
        }

        Used++;
        if (_failedAt.Contains(takeoff))
        {
            return RetryPlan.FromStart;
        }

        _failedAt.Add(takeoff);
        return RetryPlan.Nearest;
    }

    public void Reset()
    {
        Used = 0;
        _failedAt.Clear();
    }
}
