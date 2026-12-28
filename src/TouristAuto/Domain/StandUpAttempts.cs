using System;

namespace TouristAuto.Domain;

public enum StandUpAction
{
    /// <summary>Not seated: the trip can start.</summary>
    Standing,

    Wait,

    /// <summary>Play the emote of the posture again: the game ends it.</summary>
    Emote,

    Jump,

    /// <summary>Still seated: go on anyway, the player will see why it fails.</summary>
    GiveUp,
}

/// <summary>
/// Gets the player up before a trip. Seven vistas want an emote that leaves the player seated (/lounge, /groundsit), and
/// the game refuses to teleport from there (vista 36, 26/12/2026).
/// </summary>
public sealed class StandUpAttempts
{
    /// <summary>Time given to each way of getting up, its animation included.</summary>
    private static readonly TimeSpan Each = TimeSpan.FromSeconds(2);

    private static readonly StandUpAction[] Ways = [StandUpAction.Emote, StandUpAction.Jump];

    private int _tried;
    private TimeSpan _since;

    /// <param name="now">Any clock that only goes forward.</param>
    public StandUpAction Next(bool seated, TimeSpan now)
    {
        if (!seated)
        {
            _tried = 0;
            return StandUpAction.Standing;
        }

        if (_tried > 0 && now - _since < Each)
        {
            return StandUpAction.Wait;
        }

        if (_tried == Ways.Length)
        {
            _tried = 0;
            return StandUpAction.GiveUp;
        }

        _since = now;
        return Ways[_tried++];
    }
}
