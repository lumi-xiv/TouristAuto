using System;
using System.Numerics;

namespace TouristAuto.Domain;

public enum UnstuckAction
{
    None,
    Jump,
    Recalculate,
    GiveUp,
}

/// <summary>
/// Decides what to do when the player stops progressing while vnavmesh is moving: vnavmesh cannot jump, so
/// small obstacles (steps, fences) block it. Alternates a jump and a path recalculation, then gives up.
/// Idea from Questionable's movement controller (recalculate, jump now and then); own implementation.
/// </summary>
public sealed class UnstuckTracker(TimeSpan sampleInterval, float minProgress, int maxAttempts, int maxTotalJumps)
{
    /// <summary>New paths that start from the same place, within <see cref="SamePlace"/>, before giving up. The trips that got
    /// free did it with one; vista 259 asked for twenty and never did (26/12/2026).</summary>
    private const int MaxPathsFromOnePlace = 3;
    private const float SamePlace = 3f;

    private Vector3 _stuckAt;
    private int _pathsFromThere;
    private Vector3 _lastPosition;
    private TimeSpan _lastSample;

    /// <summary>One sample per second, 0.5 y of progress, 6 attempts in a row, 20 jumps per trip.</summary>
    public static UnstuckTracker CreateDefault() => new(TimeSpan.FromSeconds(1), 0.5f, 6, 20);

    /// <summary>Consecutive samples without progress.</summary>
    public int Attempts { get; private set; }

    /// <summary>Jumps requested since <see cref="Reset"/>, progress or not (stops endless jump loops).</summary>
    public int TotalJumps { get; private set; }

    public void Reset(Vector3 position, TimeSpan now)
    {
        _lastPosition = position;
        _lastSample = now;
        Attempts = 0;
        TotalJumps = 0;
        _pathsFromThere = 0;
    }

    /// <summary>
    /// Starts counting again (after a new path, or when movement resumes) but keeps <see cref="TotalJumps"/>,
    /// so the per-trip jump cap still holds, and the place it was stuck at.
    /// </summary>
    public void ResetAttempts(Vector3 position, TimeSpan now)
    {
        _lastPosition = position;
        _lastSample = now;
        Attempts = 0;
    }

    public UnstuckAction Sample(Vector3 position, TimeSpan now)
    {
        if (now - _lastSample < sampleInterval)
        {
            return UnstuckAction.None;
        }

        var moved = Vector3.Distance(position, _lastPosition);
        _lastPosition = position;
        _lastSample = now;

        if (moved >= minProgress)
        {
            Attempts = 0;
            return UnstuckAction.None;
        }

        Attempts++;
        if (Attempts > maxAttempts)
        {
            return UnstuckAction.GiveUp;
        }

        if (Attempts % 2 == 0)
        {
            return MayTryAnotherPath(position) ? UnstuckAction.Recalculate : UnstuckAction.GiveUp;
        }

        if (TotalJumps >= maxTotalJumps)
        {
            return UnstuckAction.GiveUp;
        }

        TotalJumps++;
        return UnstuckAction.Jump;
    }

    private bool MayTryAnotherPath(Vector3 position)
    {
        if (_pathsFromThere == 0 || Vector3.Distance(position, _stuckAt) > SamePlace)
        {
            _stuckAt = position;
            _pathsFromThere = 0;
        }

        return ++_pathsFromThere <= MaxPathsFromOnePlace;
    }
}
