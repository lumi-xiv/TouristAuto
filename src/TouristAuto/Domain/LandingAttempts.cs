using System.Collections.Generic;
using System.Numerics;

namespace TouristAuto.Domain;

/// <summary>
/// Sees a mount that hangs in the air beside a narrow spot (#047 Quarrymill, 26/12/2026: 0.4 yalm off the top of the
/// ledge, 8 yalms above the ground): dismounting there does nothing. The way out is to go up and land again from right
/// above the spot.
/// </summary>
public sealed class LandingAttempts
{
    public const int MaxNewLandings = 2;

    /// <summary>Above the spot, before landing again.</summary>
    private const float Above = 3f;

    /// <summary>A descent moves far more than this between two dismounts, one second apart.</summary>
    private const float Still = 0.3f;

    /// <summary>Dismounts in a row that did not move the player.</summary>
    private const int StillDismounts = 2;

    private Vector3? _last;
    private int _still;
    private int _newLandings;

    public static IReadOnlyList<Vector3> PathAbove(Vector3 here, Vector3 spot)
    {
        var height = float.Max(here.Y, spot.Y) + Above;
        return [here with { Y = height }, spot with { Y = height }];
    }

    /// <summary>To call after each dismount asked. True: land again from above.</summary>
    public bool IsHanging(Vector3 position, bool inFlight)
    {
        var moved = _last is not { } last || Vector3.Distance(last, position) > Still;
        _last = position;
        _still = moved || !inFlight ? 0 : _still + 1;
        if (_still < StillDismounts || _newLandings >= MaxNewLandings)
        {
            return false;
        }

        _newLandings++;
        _still = 0;
        _last = null;
        return true;
    }

    public void Reset()
    {
        _last = null;
        _still = 0;
        _newLandings = 0;
    }
}
