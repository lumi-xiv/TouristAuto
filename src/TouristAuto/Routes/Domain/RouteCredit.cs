using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TouristAuto.Routes;

/// <summary>
/// Who made a route, who confirmed it works and when (like the "Author" and "LastChecked" of Questionable's paths):
/// the line shown to the player ("by Lumi, checked 21/12/2026"), and the route after an edit or a check.
/// </summary>
public static class RouteCredit
{
    /// <returns>"by Lumi, checked 21/12/2026", "by pot0to, checked 21/12/2026 by Lumi", "by Lumi, not checked yet".</returns>
    public static string Line(Route route)
    {
        var by = route.Author is { } author ? $"by {author}" : "author unknown";
        if (route.Checked is not { } check)
        {
            return $"{by}, not checked yet";
        }

        var checker = string.Equals(check.By, route.Author, StringComparison.OrdinalIgnoreCase) ? string.Empty : $" by {check.By}";
        return $"{by}, checked {Day(check.Date)}{checker}";
    }

    /// <returns>"recorded 20/12/2026, edited 21/12/2026" (local time zone), or null when no date is known.</returns>
    public static string? History(Route route)
    {
        var parts = new List<string>();
        if (route.Recorded is { } recorded)
        {
            parts.Add($"recorded {Day(DateOnly.FromDateTime(recorded.ToLocalTime().DateTime))}");
        }

        if (route.Edited is { } edited)
        {
            parts.Add($"edited {Day(DateOnly.FromDateTime(edited.ToLocalTime().DateTime))}");
        }

        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>
    /// The route saved from the editor: the new points, the editor added to the authors, dated; the check dropped
    /// (the route checked is not this one any more); recording date and erased tries kept.
    /// </summary>
    public static Route AfterEdit(Route? previous, string name, uint territory, IEnumerable<RoutePoint> points, string? editor,
        DateTimeOffset now) =>
        new(name, territory, points.ToList())
        {
            Recorded = previous?.Recorded,
            FailedTriesErased = previous?.FailedTriesErased ?? 0,
            Author = WithAuthor(previous?.Author, editor),
            Edited = now,
            Checked = null,
        };

    /// <summary>The route once a trip played it to the end and arrived where it should: checked, if it was not yet. Null when
    /// there is nothing to sign: no name to sign with, or the file no longer holds the route played.</summary>
    public static Route? AfterReplay(Route? stored, IReadOnlyList<RoutePoint> played, string? by, DateTimeOffset now) =>
        stored is { Checked: null } && by is not null && RouteFile.Fingerprint(stored.Points) == RouteFile.Fingerprint(played)
            ? MarkChecked(stored, by, now)
            : null;

    /// <summary>The same route, checked by <paramref name="by"/> on the local day of <paramref name="now"/>.</summary>
    public static Route MarkChecked(Route route, string by, DateTimeOffset now) =>
        route with { Checked = new RouteCheck(by, DateOnly.FromDateTime(now.ToLocalTime().DateTime)) };

    /// <summary>The authors after <paramref name="editor"/> saved the route: added once, never in place of the others.</summary>
    public static string? WithAuthor(string? previous, string? editor)
    {
        if (string.IsNullOrWhiteSpace(editor))
        {
            return string.IsNullOrWhiteSpace(previous) ? null : previous;
        }

        editor = editor.Trim();
        if (string.IsNullOrWhiteSpace(previous))
        {
            return editor;
        }

        return previous.Contains(editor, StringComparison.OrdinalIgnoreCase) ? previous : $"{previous}, {editor}";
    }

    private static string Day(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
