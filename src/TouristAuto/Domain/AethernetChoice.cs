using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace TouristAuto.Domain;

/// <summary>A trip within a city: on foot, by the aethernet from a shard in sight, or by teleport (then the aethernet).</summary>
/// <param name="Seconds">Estimated time to the target.</param>
/// <param name="Teleport">Main aetheryte to teleport to first (null: no teleport).</param>
/// <param name="From">Aetheryte or shard to walk to and take the aethernet from (null: on foot, or by teleport).</param>
/// <param name="To">Where the aethernet leads (null: no aethernet).</param>
public sealed record CityTrip(float Seconds, AetheryteSpot? Teleport, AetheryteSpot? From, AetheryteSpot? To)
{
    public bool IsWalk => Teleport is null && To is null;
}

/// <summary>Fastest way to a place of a city: walking, aethernet or teleport. Distances are straight lines.</summary>
public static class AethernetChoice
{
    /// <summary>Straight-line pace on foot in Kugane (y/s): 396y in 108 s over three walks (3.0 to 4.4, 23 and 24/12/2026).</summary>
    private const float Pace = 3.65f;

    /// <summary>From the request to walking again (24/12/2026).</summary>
    private const float TeleportSeconds = 8f;

    /// <summary>Settling, menu and loading screen (24/12/2026: 4 to 5 s).</summary>
    private const float AethernetSeconds = 5f;

    /// <summary>What each must save to be preferred: the estimates are rough, and a teleport costs gil.</summary>
    private const float AethernetMargin = 1f;
    private const float TeleportMargin = 2f;

    /// <summary>The teleport leads this close to the aetheryte.</summary>
    private const float ArrivalReach = 30f;

    /// <summary>Whether to take the aethernet right after a teleport to the main aetheryte.</summary>
    public static bool IsWorth(float fromAetheryte, float fromShard) =>
        (fromAetheryte - fromShard) / Pace > AethernetSeconds + AethernetMargin;

    /// <param name="main">Aetheryte a teleport leads to, null when there is none in this zone.</param>
    /// <param name="shards">Attuned shards of the city in this zone (empty when the aethernet cannot be used).</param>
    /// <param name="inSight">Those the player can walk to now, the main aetheryte included.</param>
    public static CityTrip Fastest(Vector2 here, Vector2 target, AetheryteSpot? main, IReadOnlyList<AetheryteSpot> shards,
        IReadOnlyList<AetheryteSpot> inSight)
    {
        var best = new CityTrip(Walk(here, target), null, null, null);
        var bestScore = best.Seconds;

        foreach (var from in inSight)
        {
            foreach (var to in main is null ? shards : shards.Append(main))
            {
                if (to != from)
                {
                    Consider(new CityTrip(Walk(here, from.PositionXz) + AethernetSeconds + Walk(to.PositionXz, target), null, from, to),
                        AethernetMargin);
                }
            }
        }

        if (main is not null)
        {
            Consider(new CityTrip(TeleportSeconds + Walk(main.PositionXz, target), main, null, null), TeleportMargin);
            foreach (var to in shards)
            {
                Consider(new CityTrip(TeleportSeconds + AethernetSeconds + Walk(to.PositionXz, target), main, null, to),
                    TeleportMargin + AethernetMargin);
            }
        }

        return best;

        void Consider(CityTrip trip, float margin)
        {
            if (trip.Seconds + margin < bestScore)
            {
                best = trip;
                bestScore = trip.Seconds + margin;
            }
        }
    }

    /// <summary>
    /// Whether a teleport within the same zone is over. The place is not enough: the player may have been next to the
    /// aetheryte already, and the cast would still be running.
    /// </summary>
    /// <param name="loaded">A loading screen was seen since the teleport was asked for.</param>
    public static bool HasArrived(float fromAetheryte, bool loaded) => loaded && fromAetheryte <= ArrivalReach;

    public static float Walk(Vector2 from, Vector2 to) => Vector2.Distance(from, to) / Pace;
}
