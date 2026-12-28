using System.Numerics;

namespace TouristAuto.Domain;

/// <summary>
/// Sees a trip go on foot although a flight was asked for. Only the walk since the last time the player was busy counts:
/// a trip may also fly to a ferryman, get off the mount and talk to him (#031, 26/12/2026).
/// </summary>
public sealed class WalkOffWatch
{
    private const float MaxWalk = 5f;
    private const float LastWalk = 20f;

    /// <summary>Farther than this between two frames is a teleport.</summary>
    private const float Teleport = 20f;

    private Vector3? _from;
    private Vector3 _last;
    private bool _flew;

    public void Reset()
    {
        _from = null;
        _flew = false;
    }

    /// <param name="busy">On a mount, getting on it, talking to someone, casting or between two places.</param>
    public bool Sample(Vector3 here, Vector3 goal, bool busy)
    {
        _flew |= busy;
        if (_from is null || busy || Vector3.Distance(_last, here) > Teleport)
        {
            _from = here;
        }

        _last = here;
        return !_flew && Vector3.Distance(_from.Value, here) > MaxWalk && Vector3.Distance(here, goal) > LastWalk;
    }
}
