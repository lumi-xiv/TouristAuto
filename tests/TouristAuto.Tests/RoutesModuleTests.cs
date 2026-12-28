using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>
/// The Routes module must be able to leave TouristAuto one day (as a plugin of its own): none of its files may use
/// the rest of the plugin.
/// </summary>
public class RoutesModuleTests
{
    [Fact]
    public void The_routes_module_does_not_depend_on_the_rest_of_the_plugin()
    {
        var folder = Path.Combine(RepoRoot(), "src", "TouristAuto", "Routes");
        Assert.True(Directory.Exists(folder), $"{folder} is missing");
        var files = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories).ToList();
        Assert.NotEmpty(files);

        var offenders = files
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (File: f, Index: i, Line: line)))
            .Where(x => Regex.IsMatch(x.Line, @"\bTouristAuto\.(?!Routes\b)\w"))
            .Select(x => $"{Path.GetFileName(x.File)}:{x.Index + 1}: {x.Line.Trim()}")
            .ToList();
        Assert.Empty(offenders);
    }

    internal static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TouristAuto.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("TouristAuto.slnx not found above the test folder.");
    }
}
