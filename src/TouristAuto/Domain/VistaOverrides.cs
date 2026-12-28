using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using TouristAuto.Routes;

namespace TouristAuto.Domain;

/// <summary>Hand-made correction for one vista: a reachable position, a hint, and/or a jump puzzle.</summary>
public sealed record VistaOverride(Vector3? Position, string? Comment, JumpPuzzle? JumpPuzzle = null);

/// <summary>
/// The vista needs jumps vnavmesh cannot do. With a recorded <see cref="Route"/>, the puzzle is done
/// automatically from its first point. Without one, travel stops at <see cref="Start"/> (or right after the
/// teleport when unknown) and shows <see cref="Guide"/>.
/// </summary>
public sealed record JumpPuzzle(Vector3? Start, string? Guide, IReadOnlyList<RoutePoint>? Route = null)
{
    /// <summary>The vista whose jump puzzle leads to this one's start (vista 195 starts on the roof of vista 168).</summary>
    public int? After { get; init; }

    /// <summary>The routes of the puzzles to do before this one, resolved from <see cref="After"/> (see <see cref="RouteChain"/>).</summary>
    public IReadOnlyList<RoutePart>? LeadParts { get; init; }

    /// <summary>The points of <see cref="LeadParts"/> in a row.</summary>
    public IReadOnlyList<RoutePoint>? Lead => LeadParts?.SelectMany(p => p.Points).ToList();

    /// <summary>Who made the route ("Lumi"), if known.</summary>
    public string? Author { get; init; }

    /// <summary>The last check that the route works, if any.</summary>
    public RouteCheck? Checked { get; init; }

    /// <summary>Where travel by navmesh ends: the explicit start, else the first point of the route.</summary>
    public Vector3? EffectiveStart => Start ?? (Route is { Count: > 0 } r ? r[0].At : null);
}

/// <summary>
/// Corrections keyed by vista number (1-based, as shown in game), loaded from Data/vistas.jsonc.
/// Duplicates and malformed entries throw instead of being silently skipped.
/// </summary>
public static class VistaOverrides
{
    public const int MaxVistaNumber = 340;

    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static IReadOnlyDictionary<int, VistaOverride> Parse(string json)
    {
        var file = JsonSerializer.Deserialize<FileModel>(json, Options)
                   ?? throw new JsonException("Empty vista data file.");

        var result = new Dictionary<int, VistaOverride>();
        foreach (var (key, entry) in file.Vistas ?? [])
        {
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number < 1 || number > MaxVistaNumber)
            {
                throw new JsonException($"Invalid vista number '{key}' (expected 1 to {MaxVistaNumber}).");
            }

            var position = ToVector(number, "position", entry.Position);
            if (entry.Route is not null && entry.JumpPuzzle is not null)
            {
                throw new JsonException($"Vista {number}: \"route\" and \"jumpPuzzle\" cannot both be there.");
            }

            var puzzle = (entry.JumpPuzzle ?? entry.Route) is { } p
                ? new JumpPuzzle(ToVector(number, "jumpPuzzle.start", p.Start), p.Guide, ToRoute(number, p.Route))
                {
                    After = p.After,
                    Author = string.IsNullOrWhiteSpace(p.Author) ? null : p.Author,
                    Checked = ToCheck(number, p.Checked),
                }
                : null;

            if (entry.Route is not null && (puzzle?.Route is not { } points || RouteNaming.IsJumpPuzzle(points, puzzle.After is not null)))
            {
                throw new JsonException($"Vista {number}: \"route\" needs points, and fewer than {RouteNaming.PuzzleJumps} jumps: else it is a \"jumpPuzzle\".");
            }

            result.Add(number, new VistaOverride(position, entry.Comment, puzzle));
        }

        return result;
    }

    private static RouteCheck? ToCheck(int number, RouteFile.CheckModel? check)
    {
        try
        {
            return RouteFile.ToCheck(check, "jumpPuzzle.checked");
        }
        catch (RouteFileException e)
        {
            throw new JsonException($"Vista {number}: {e.Message}");
        }
    }

    private static List<RoutePoint>? ToRoute(int number, List<RoutePointModel>? points)
    {
        if (points is null)
        {
            return null;
        }

        if (points.Count == 0)
        {
            throw new JsonException($"Vista {number}: jumpPuzzle.route is empty.");
        }

        var route = new List<RoutePoint>(points.Count);
        for (var i = 0; i < points.Count; i++)
        {
            var at = ToVector(number, $"jumpPuzzle.route[{i}].at", points[i].At)
                     ?? throw new JsonException($"Vista {number}: jumpPuzzle.route[{i}] has no \"at\".");
            route.Add(new RoutePoint(at, points[i].Jump, points[i].Sprint, points[i].Standing, points[i].RunUp, points[i].Walk));
        }

        if (RouteFile.RunUpError(route) is { } runUpError)
        {
            throw new JsonException($"Vista {number}: jumpPuzzle.route: {runUpError}");
        }

        return route;
    }

    private static Vector3? ToVector(int number, string field, float[]? values)
    {
        if (values is null)
        {
            return null;
        }

        if (values.Length != 3)
        {
            throw new JsonException($"Vista {number}: {field} needs 3 coordinates, got {values.Length}.");
        }

        return new Vector3(values[0], values[1], values[2]);
    }

    private sealed class FileModel
    {
        [JsonPropertyName("vistas")]
        public Dictionary<string, EntryModel>? Vistas { get; set; }
    }

    private sealed class EntryModel
    {
        [JsonPropertyName("position")]
        public float[]? Position { get; set; }

        [JsonPropertyName("comment")]
        public string? Comment { get; set; }

        [JsonPropertyName("jumpPuzzle")]
        public JumpPuzzleModel? JumpPuzzle { get; set; }

        /// <summary>The same, for a route with too few jumps to be called a puzzle.</summary>
        [JsonPropertyName("route")]
        public JumpPuzzleModel? Route { get; set; }
    }

    private sealed class JumpPuzzleModel
    {
        [JsonPropertyName("start")]
        public float[]? Start { get; set; }

        [JsonPropertyName("guide")]
        public string? Guide { get; set; }

        [JsonPropertyName("route")]
        public List<RoutePointModel>? Route { get; set; }

        [JsonPropertyName("after")]
        public int? After { get; set; }

        [JsonPropertyName("author")]
        public string? Author { get; set; }

        [JsonPropertyName("checked")]
        public RouteFile.CheckModel? Checked { get; set; }
    }

    private sealed class RoutePointModel
    {
        [JsonPropertyName("at")]
        public float[]? At { get; set; }

        [JsonPropertyName("jump")]
        public bool Jump { get; set; }

        [JsonPropertyName("sprint")]
        public bool Sprint { get; set; }

        [JsonPropertyName("standing")]
        public bool Standing { get; set; }

        [JsonPropertyName("runUp")]
        public float RunUp { get; set; }

        [JsonPropertyName("walk")]
        public bool Walk { get; set; }
    }
}
