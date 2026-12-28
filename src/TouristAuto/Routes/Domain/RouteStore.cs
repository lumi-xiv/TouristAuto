using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace TouristAuto.Routes;

public enum RouteSource
{
    None,
    BuiltIn,
    Local,
}

/// <summary>The route found for a name, where it comes from, and why a local file was set aside (if one was).</summary>
public sealed record RouteLookup(Route? Route, RouteSource Source, string? Error);

/// <summary>
/// Local routes (recorded or edited in game, <c>&lt;directory&gt;/&lt;name&gt;.json</c>) take the place of the
/// built-in ones of the same name, without rebuilding the plugin: the disk is read again at each <see cref="Get"/>.
/// A local file that cannot be used is reported in <see cref="RouteLookup.Error"/>, never skipped silently.
/// Saving keeps the previous file as <c>.bak</c> and never leaves a half-written file (written aside, then moved).
/// </summary>
public sealed partial class RouteStore(string directory, Func<string, Route?> builtIn)
{
    public RouteLookup Get(string name, uint territory)
    {
        var path = PathOf(name);
        var fallback = builtIn(name);
        var fallbackSource = fallback is null ? RouteSource.None : RouteSource.BuiltIn;
        if (!File.Exists(path))
        {
            return new RouteLookup(fallback, fallbackSource, null);
        }

        string? problem;
        try
        {
            var local = RouteFile.Parse(File.ReadAllText(path));
            problem = local.Name != name ? $"it holds the route \"{local.Name}\", not \"{name}\""
                : local.Territory != territory ? $"its zone is {local.Territory}, the route is expected in zone {territory}"
                : null;
            if (problem is null)
            {
                return new RouteLookup(local, RouteSource.Local, null);
            }
        }
        catch (Exception e) when (e is RouteFileException or IOException or UnauthorizedAccessException)
        {
            problem = e.Message;
        }

        var instead = fallback is null ? "no route used" : "the built-in route is used instead";
        return new RouteLookup(fallback, fallbackSource, $"{Path.GetFileName(path)} cannot be used ({problem}): {instead}.");
    }

    /// <summary>The route read earlier (<paramref name="known"/>) is still the one <see cref="Get"/> gives: it was not
    /// recorded again or changed since.</summary>
    public bool IsCurrent(string name, uint territory, RouteLookup known)
    {
        var now = Get(name, territory);
        return now.Source == known.Source
               && (now.Route is null ? null : RouteFile.Serialize(now.Route)) == (known.Route is null ? null : RouteFile.Serialize(known.Route));
    }

    /// <summary><see cref="Save"/>, or the reason why the disk refused.</summary>
    public string? TrySave(Route route)
    {
        try
        {
            Save(route);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }

    public void Save(Route route)
    {
        var path = PathOf(route.Name);
        Directory.CreateDirectory(directory);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, RouteFile.Serialize(route));
        if (File.Exists(path))
        {
            File.Copy(path, path + ".bak", overwrite: true);
        }

        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Sets the local file aside (renamed <c>.bak</c>): the built-in route is used again. False, and nothing
    /// done, when there is no local file or no built-in route to go back to (that would leave no route at all:
    /// vista 168, 21/12/2026 22:23:25).</summary>
    public bool RevertToBuiltIn(string name)
    {
        var path = PathOf(name);
        if (!File.Exists(path) || !HasBuiltIn(name))
        {
            return false;
        }

        File.Move(path, path + ".bak", overwrite: true);
        return true;
    }

    public bool HasLocal(string name) => File.Exists(PathOf(name));

    /// <summary>Names of the local routes, usable or not (see <see cref="Get"/>).</summary>
    public IReadOnlyList<string> LocalNames() =>
        !Directory.Exists(directory) ? []
        : Directory.EnumerateFiles(directory, "*.json")
            .Where(path => Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Where(name => SafeName().IsMatch(name))
            .Order(StringComparer.Ordinal)
            .ToList();

    public bool HasBuiltIn(string name) => builtIn(name) is not null;

    /// <summary>Path of the local file of a route. Names are lower case letters, digits and dashes only.</summary>
    public string PathOf(string name)
    {
        if (!SafeName().IsMatch(name))
        {
            throw new ArgumentException($"\"{name}\" is not a valid route name (lower case letters, digits and dashes).", nameof(name));
        }

        return Path.Combine(directory, name + ".json");
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex SafeName();
}
