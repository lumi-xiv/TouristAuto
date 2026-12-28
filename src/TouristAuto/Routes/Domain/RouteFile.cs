using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TouristAuto.Routes;

public sealed class RouteFileException(string message) : Exception(message);

/// <summary>
/// The file of a local route (<c>routes/&lt;name&gt;.json</c>). Points are written one per line, in the format of
/// the plugin's built-in data (<c>at</c>, then <c>jump</c>, <c>sprint</c>, <c>standing</c> only when true), so that
/// a route can be copied there as it is. Anything wrong is refused with the faulty field named, never skipped.
/// </summary>
public static class RouteFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Route Parse(string json)
    {
        FileModel? file;
        try
        {
            file = JsonSerializer.Deserialize<FileModel>(json, Options);
        }
        catch (JsonException e)
        {
            throw new RouteFileException($"not a valid route file: {e.Message}");
        }

        if (file is null)
        {
            throw new RouteFileException("empty route file.");
        }

        if (string.IsNullOrWhiteSpace(file.Name))
        {
            throw new RouteFileException("the route has no \"name\".");
        }

        if (file.Territory is not { } territory)
        {
            throw new RouteFileException("the route has no \"territory\".");
        }

        if (file.Route is not { Count: > 0 } points)
        {
            throw new RouteFileException("the route is empty (no \"route\" points).");
        }

        var route = new List<RoutePoint>(points.Count);
        for (var i = 0; i < points.Count; i++)
        {
            if (points[i] is not { At: { } at } point)
            {
                throw new RouteFileException($"route[{i}] has no \"at\".");
            }

            if (at.Length != 3)
            {
                throw new RouteFileException($"route[{i}].at needs 3 coordinates, got {at.Length}.");
            }

            route.Add(new RoutePoint(new Vector3(at[0], at[1], at[2]), point.Jump, point.Sprint, point.Standing, point.RunUp, point.Walk));
        }

        if (RunUpError(route) is { } runUpError)
        {
            throw new RouteFileException(runUpError);
        }

        return new Route(file.Name, territory, route)
        {
            Checked = ToCheck(file.Checked, "checked"),
            Recorded = file.Recorded,
            FailedTriesErased = file.FailedTriesErased,
            Author = string.IsNullOrWhiteSpace(file.Author) ? null : file.Author,
            Edited = file.Edited,
        };
    }

    public static string Serialize(Route route)
    {
        var json = new StringBuilder();
        json.Append("{\n");
        json.Append($"  \"name\": {JsonSerializer.Serialize(route.Name)},\n");
        json.Append(CultureInfo.InvariantCulture, $"  \"territory\": {route.Territory},\n");
        if (route.Author is { } author)
        {
            json.Append($"  \"author\": {JsonSerializer.Serialize(author)},\n");
        }

        if (route.Checked is { } check)
        {
            json.Append("  ").Append(CheckField(check)).Append(",\n");
        }

        if (route.Recorded is { } recorded)
        {
            json.Append(CultureInfo.InvariantCulture, $"  \"recorded\": \"{recorded.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss'Z'}\",\n");
        }

        if (route.Edited is { } edited)
        {
            json.Append(CultureInfo.InvariantCulture, $"  \"edited\": \"{edited.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss'Z'}\",\n");
        }

        json.Append(CultureInfo.InvariantCulture, $"  \"failedTriesErased\": {route.FailedTriesErased},\n");
        json.Append(PointArray(route.Points, "  ", "    "));
        json.Append("\n}\n");
        return json.ToString();
    }

    /// <summary>
    /// The <c>"route": [...]</c> array to paste in place of the route of a vista in the built-in data file (where
    /// routes sit 12 spaces in), after its <c>"author"</c> and <c>"checked"</c> fields when known.
    /// </summary>
    public static string ToVistasJsonc(IReadOnlyList<RoutePoint> points, string? author = null, RouteCheck? check = null)
    {
        var indent = new string(' ', 12);
        var fields = new List<string>();
        if (author is not null)
        {
            fields.Add($"\"author\": {JsonSerializer.Serialize(author)},");
        }

        if (check is not null)
        {
            fields.Add(CheckField(check) + ",");
        }

        var head = string.Concat(fields.Select((field, i) => (i == 0 ? string.Empty : indent) + field + "\n"));
        return head + PointArray(points, fields.Count == 0 ? string.Empty : indent, new string(' ', 16), indent);
    }

    /// <summary>A check read from a file: both fields needed, the date as yyyy-MM-dd.</summary>
    public static RouteCheck? ToCheck(CheckModel? model, string field)
    {
        if (model is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(model.By))
        {
            throw new RouteFileException($"\"{field}\" has no \"by\" (who checked the route).");
        }

        if (!DateOnly.TryParseExact(model.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new RouteFileException($"\"{field}\" needs a \"date\" written yyyy-MM-dd, got \"{model.Date}\".");
        }

        return new RouteCheck(model.By, date);
    }

    private static string CheckField(RouteCheck check) =>
        $"\"checked\": {{ \"by\": {JsonSerializer.Serialize(check.By)}, \"date\": \"{check.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}\" }}";

    private static string PointArray(IReadOnlyList<RoutePoint> points, string firstIndent, string pointIndent, string? closingIndent = null)
    {
        var text = new StringBuilder();
        text.Append(firstIndent).Append("\"route\": [\n");
        for (var i = 0; i < points.Count; i++)
        {
            text.Append(pointIndent).Append(Point(points[i])).Append(i < points.Count - 1 ? ",\n" : "\n");
        }

        text.Append(closingIndent ?? firstIndent).Append(']');
        return text.ToString();
    }

    private static string Point(RoutePoint p) =>
        string.Create(CultureInfo.InvariantCulture, $"{{ \"at\": [{p.At.X:0.00}, {p.At.Y:0.00}, {p.At.Z:0.00}]")
        + (p.Jump ? ", \"jump\": true" : string.Empty)
        + (p.Sprint ? ", \"sprint\": true" : string.Empty)
        + (p.Standing ? ", \"standing\": true" : string.Empty)
        + (p.RunUp > 0 ? string.Create(CultureInfo.InvariantCulture, $", \"runUp\": {p.RunUp:0.00}") : string.Empty)
        + (p.Walk ? ", \"walk\": true" : string.Empty)
        + " }";

    /// <summary>
    /// Tells two versions of a route apart by its points as written in a file: positions rounded the same way, jump
    /// kinds and run-ups. Name, author and dates do not count.
    /// </summary>
    public static string Fingerprint(IReadOnlyList<RoutePoint> points) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", points.Select(Point)))));

    /// <summary>The first "runUp" that cannot be replayed, named by its point number (1-based), or null.</summary>
    public static string? RunUpError(IReadOnlyList<RoutePoint> route)
    {
        for (var i = 0; i < route.Count; i++)
        {
            if (RouteEdit.RunUpProblem(route[i]) is { } problem)
            {
                return $"point {i + 1}: {problem} (\"runUp\": {route[i].RunUp.ToString(CultureInfo.InvariantCulture)}).";
            }
        }

        return null;
    }

    private sealed class FileModel
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("territory")]
        public uint? Territory { get; set; }

        [JsonPropertyName("author")]
        public string? Author { get; set; }

        [JsonPropertyName("recorded")]
        public DateTimeOffset? Recorded { get; set; }

        [JsonPropertyName("edited")]
        public DateTimeOffset? Edited { get; set; }

        [JsonPropertyName("checked")]
        public CheckModel? Checked { get; set; }

        [JsonPropertyName("failedTriesErased")]
        public int FailedTriesErased { get; set; }

        [JsonPropertyName("route")]
        public List<PointModel?>? Route { get; set; }
    }

    /// <summary>The <c>"checked"</c> object of a route, in a local file or in the built-in data.</summary>
    public sealed class CheckModel
    {
        [JsonPropertyName("by")]
        public string? By { get; set; }

        [JsonPropertyName("date")]
        public string? Date { get; set; }
    }

    private sealed class PointModel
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
