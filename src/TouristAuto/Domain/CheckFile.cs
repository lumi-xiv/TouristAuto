using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TouristAuto.Domain;

/// <summary>
/// The proven vistas shipped with the plugin (Data/checks.jsonc), and the text to paste there from the results of a check.
/// As strict as the other data files: a wrong entry is refused, not skipped.
/// </summary>
public static class CheckFile
{
    private const string DateFormat = "yyyy-MM-dd";

    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static IReadOnlyDictionary<int, VistaCheck> Parse(string json)
    {
        var file = JsonSerializer.Deserialize<FileModel>(json, Options) ?? throw new JsonException("Empty check file.");
        var checks = new Dictionary<int, VistaCheck>();
        foreach (var (key, entry) in file.Checks ?? [])
        {
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number is < 1 or > VistaOverrides.MaxVistaNumber)
            {
                throw new JsonException($"Invalid vista number '{key}' (expected 1 to {VistaOverrides.MaxVistaNumber}).");
            }

            checks.Add(number, ToCheck(number, entry));
        }

        return checks;
    }

    /// <summary>Only what is proven, by number. A vista logged by the game stays in it when its last replay failed.</summary>
    public static string Write(IEnumerable<(int Number, string Way, CheckStatus Status)> vistas)
    {
        var lines = vistas
            .Where(v => v.Status.State is CheckState.Verified or CheckState.Checked)
            .OrderBy(v => v.Number)
            .Select(v => Line(v.Number, v.Way, v.Status));
        return new StringBuilder("{\n    \"checks\": {\n")
            .AppendJoin(",\n", lines)
            .Append("\n    }\n}\n")
            .ToString();
    }

    private static string Line(int number, string way, CheckStatus status)
    {
        var by = status.State == CheckState.Verified ? "game" : "zone";
        var at = (status.ProvenAt ?? DateTimeOffset.UtcNow).ToLocalTime().ToString(DateFormat, CultureInfo.InvariantCulture);
        var margin = status.Margin is { } m ? string.Create(CultureInfo.InvariantCulture, $" \"margin\": {m:0.00},") : string.Empty;
        return $"        \"{number}\": {{ \"by\": \"{by}\", \"at\": \"{at}\",{margin} \"way\": \"{way}\" }}";
    }

    private static VistaCheck ToCheck(int number, EntryModel entry)
    {
        var by = entry.By switch
        {
            "game" => ProvenBy.Game,
            "zone" => ProvenBy.Zone,
            _ => throw new JsonException($"Vista {number}: \"by\" must be \"game\" or \"zone\"."),
        };
        if (!DateOnly.TryParseExact(entry.At, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
        {
            throw new JsonException($"Vista {number}: \"at\" must be a date, year first (2026-12-26).");
        }

        if (string.IsNullOrWhiteSpace(entry.Way))
        {
            throw new JsonException($"Vista {number}: \"way\" is missing.");
        }

        if (by == ProvenBy.Zone && entry.Margin < 0)
        {
            throw new JsonException($"Vista {number}: \"margin\" cannot be negative, the feet were in the zone.");
        }

        // Noon: the same day wherever the player lives.
        return new VistaCheck { Way = entry.Way, By = by, ProvenAt = new DateTimeOffset(at, new TimeOnly(12, 0), TimeSpan.Zero), Margin = entry.Margin };
    }

    private sealed class FileModel
    {
        [JsonPropertyName("checks")]
        public Dictionary<string, EntryModel>? Checks { get; set; }
    }

    private sealed class EntryModel
    {
        [JsonPropertyName("by")]
        public string? By { get; set; }

        [JsonPropertyName("at")]
        public string? At { get; set; }

        [JsonPropertyName("margin")]
        public float? Margin { get; set; }

        [JsonPropertyName("way")]
        public string? Way { get; set; }
    }
}
