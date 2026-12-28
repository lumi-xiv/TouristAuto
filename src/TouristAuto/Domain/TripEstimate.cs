using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using TouristAuto.Routes;

namespace TouristAuto.Domain;

/// <summary>Seconds a trip takes, from leaving to the vista logged. Kept in the configuration; the first values are guesses.</summary>
public sealed class TripTimes
{
    public double SameZone { get; set; } = 45;
    public double OtherZone { get; set; } = 75;
}

/// <summary>How long the next trip should take, learned from the trips that went well.</summary>
/// <param name="save">Called after every change of <paramref name="times"/>.</param>
public sealed class TripEstimate(TripTimes times, Action save)
{
    /// <summary>Share of the last trip in the average.</summary>
    private const double Weight = 0.2;
    private const double Shortest = 10;
    private const double Longest = 300;

    /// <summary>Running speed, and what a jump adds. Checked on the recorded routes (26/12/2026): #165 42 s for 38 s
    /// measured, #168 88 for 81, #263 58 for 61, #300 97 for 103.</summary>
    private const double Speed = 6;
    private const double JumpSeconds = 0.75;

    public TimeSpan Of(bool sameZone) => TimeSpan.FromSeconds(sameZone ? times.SameZone : times.OtherZone);

    /// <summary>A tour of many vistas, whatever their zones.</summary>
    public TimeSpan OfTour(int vistas, TimeSpan pause) => vistas * (((Of(true) + Of(false)) / 2) + pause);

    public void Learn(bool sameZone, TimeSpan measured)
    {
        var seconds = Math.Clamp(measured.TotalSeconds, Shortest, Longest);
        if (sameZone)
        {
            times.SameZone += Weight * (seconds - times.SameZone);
        }
        else
        {
            times.OtherZone += Weight * (seconds - times.OtherZone);
        }

        save();
    }

    /// <summary>Time to play a recorded jump route from its first point.</summary>
    public static TimeSpan OfRoute(IReadOnlyList<RoutePoint> route)
    {
        var length = route.Zip(route.Skip(1), (a, b) => (double)Vector3.Distance(a.At, b.At)).Sum();
        return TimeSpan.FromSeconds((length / Speed) + (JumpSeconds * route.Count(p => p.Jump)));
    }
}
