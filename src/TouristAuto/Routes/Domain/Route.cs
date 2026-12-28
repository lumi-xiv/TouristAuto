using System;
using System.Collections.Generic;

namespace TouristAuto.Routes;

/// <summary>Who confirmed that a route works, and on which day (like the "LastChecked" of Questionable's paths).</summary>
public sealed record RouteCheck(string By, DateOnly Date);

/// <summary>
/// A recorded route: a name (file name, "vista-035"), the zone it is in (TerritoryType row id) and its points.
/// Nothing else: the module knows nothing of what the route leads to.
/// </summary>
public sealed record Route(string Name, uint Territory, IReadOnlyList<RoutePoint> Points)
{
    /// <summary>When it was recorded (UTC), if known.</summary>
    public DateTimeOffset? Recorded { get; init; }

    /// <summary>Who recorded or edited it ("Lumi", "pot0to, Lumi"), if known.</summary>
    public string? Author { get; init; }

    /// <summary>When it was last saved from the editor (UTC), if ever.</summary>
    public DateTimeOffset? Edited { get; init; }

    /// <summary>The last check that it works, or null; any change drops it.</summary>
    public RouteCheck? Checked { get; init; }

    /// <summary>How many failed tries the recorder erased while it was recorded.</summary>
    public int FailedTriesErased { get; init; }
}
