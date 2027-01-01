using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>
/// Dalamud shows what is new under an update from the plugin list, which takes it from CHANGELOG.md
/// (.github/write-pluginmaster.ps1): a version without its section cannot be published.
/// </summary>
public class ChangelogTests
{
    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path]));

    private static string Root([CallerFilePath] string thisFile = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    [Fact]
    public void The_version_of_the_plugin_says_what_is_new()
    {
        var version = Regex.Match(Read("src", "TouristAuto", "TouristAuto.csproj"), "<Version>(.+)</Version>").Groups[1].Value;
        var sections = Regex.Split(Read("CHANGELOG.md").ReplaceLineEndings("\n"), "^## ", RegexOptions.Multiline);

        var section = Assert.Single(sections, s => Regex.IsMatch(s, $@"^\[?{Regex.Escape(version)}\]?(\s|$)"));
        Assert.Contains("\n- ", section);
    }

    [Fact]
    public void The_plugin_list_carries_what_is_new()
    {
        Assert.Contains("$plugin.Changelog =", Read(".github", "write-pluginmaster.ps1"));
    }
}
