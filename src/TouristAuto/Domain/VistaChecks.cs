using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using TouristAuto.Routes;

namespace TouristAuto.Domain;

/// <summary>How sure it is that the plugin can do a vista.</summary>
public enum CheckState
{
    /// <summary>Never tried since its goal or its route is what it is.</summary>
    Unknown,

    /// <summary>The last try failed.</summary>
    ToFix,

    /// <summary>Replayed, with the feet in the zone when the emote was played.</summary>
    Checked,

    /// <summary>Logged by the game during a trip of the plugin.</summary>
    Verified,
}

public enum ProvenBy
{
    Nothing,
    Zone,
    Game,
}

/// <summary>What the trips to a vista showed, kept in the configuration or shipped in Data/checks.jsonc.</summary>
public sealed class VistaCheck
{
    /// <summary>The goal or the route it is about (<see cref="VistaChecks.WayOf"/>): it says nothing about another one.</summary>
    public string Way { get; set; } = string.Empty;

    public ProvenBy By { get; set; }

    public DateTimeOffset? ProvenAt { get; set; }

    /// <summary>From the feet to the nearest side of the zone when it was proven, if known.</summary>
    public float? Margin { get; set; }

    /// <summary>Why the last try failed; null when it did not.</summary>
    public string? Problem { get; set; }

    public DateTimeOffset? ProblemAt { get; set; }
}

/// <param name="Problem">Why the last try failed. A vista logged by the game stays verified, with the problem beside it.</param>
public readonly record struct CheckStatus(CheckState State, DateTimeOffset? ProvenAt, float? Margin, string? Problem, DateTimeOffset? ProblemAt);

/// <summary>A vista and its check, for the report.</summary>
public sealed record CheckEntry(int Number, string Name, CheckStatus Status);

/// <summary>
/// Which vistas are proven, from the trips made here and from the list shipped with the plugin. It is about the places,
/// not about a character: what one character proved holds for the others.
/// </summary>
/// <param name="local">By vista number, kept in the configuration.</param>
/// <param name="shipped">By vista number.</param>
/// <param name="save">Called after every change of <paramref name="local"/>.</param>
public sealed class VistaChecks(IDictionary<int, VistaCheck> local, IReadOnlyDictionary<int, VistaCheck> shipped, Action save)
{
    /// <summary>Tells what a trip aims at: its jump route if it has one, else the place where the emote is played.</summary>
    public static string WayOf(Vector3 goal, IReadOnlyList<RoutePoint>? route) =>
        route is null
            ? string.Create(CultureInfo.InvariantCulture, $"{Rounded(goal.X):0.00},{Rounded(goal.Y):0.00},{Rounded(goal.Z):0.00}")
            : "route " + RouteFile.Fingerprint(route)[..16];

    public void Record(string way, TourResult result, DateTimeOffset now)
    {
        var by = result.Outcome switch
        {
            TourOutcome.Logged => ProvenBy.Game,
            TourOutcome.SimulatedOk when result.Margin >= 0 => ProvenBy.Zone,
            _ => ProvenBy.Nothing,
        };
        if (by == ProvenBy.Nothing && (result.Outcome != TourOutcome.Failed || result.Unrelated))
        {
            return;
        }

        if (Current(local.TryGetValue(result.Number, out var known) ? known : null, way) is not { } check)
        {
            local[result.Number] = check = new VistaCheck { Way = way };
        }

        if (by == ProvenBy.Nothing)
        {
            check.Problem = result.Reason ?? $"failed at {result.Step}";
            check.ProblemAt = now;
        }
        else
        {
            check.Problem = null;
            check.ProblemAt = null;
            if (by >= check.By)
            {
                check.By = by;
                check.ProvenAt = now;
                check.Margin = result.Margin;
            }
        }

        save();
    }

    public CheckStatus StatusOf(int number, string way)
    {
        var here = Current(local.TryGetValue(number, out var l) ? l : null, way);
        var given = Current(shipped.TryGetValue(number, out var s) ? s : null, way);
        var proof = (given?.By ?? ProvenBy.Nothing) > (here?.By ?? ProvenBy.Nothing) ? given : here;
        var state = proof?.By == ProvenBy.Game ? CheckState.Verified
            : here?.Problem is not null ? CheckState.ToFix
            : proof?.By == ProvenBy.Zone ? CheckState.Checked
            : CheckState.Unknown;
        return new CheckStatus(state, proof?.ProvenAt, proof?.Margin, here?.Problem, here?.ProblemAt);
    }

    private static VistaCheck? Current(VistaCheck? check, string way) => check?.Way == way ? check : null;

    /// <summary>Never "-0.00".</summary>
    private static float Rounded(float value) => MathF.Round(value, 2) + 0f;
}
