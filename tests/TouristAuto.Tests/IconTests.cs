using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Xunit;

namespace TouristAuto.Tests;

/// <summary>
/// Dalamud finds the icon in two different ways: a file next to the DLL for a local plugin, an address in the manifest
/// for an installed one. Each has been missing once.
/// </summary>
public class IconTests
{
    private static string Root([CallerFilePath] string thisFile = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    [Fact]
    public void The_icon_has_the_size_Dalamud_wants()
    {
        var png = File.ReadAllBytes(Path.Combine(Root(), "icon.png"));

        Assert.Equal(512, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal(512, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
    }

    [Fact]
    public void A_local_plugin_gets_the_icon_file()
    {
        var project = File.ReadAllText(Path.Combine(Root(), "src", "TouristAuto", "TouristAuto.csproj"));

        Assert.Contains("""Include="..\..\icon.png" Link="images\icon.png" CopyToOutputDirectory="PreserveNewest" """.Trim(), project);
    }

    [Fact]
    public void An_installed_plugin_gets_the_icon_address()
    {
        var manifest = File.ReadAllLines(Path.Combine(Root(), "src", "TouristAuto", "TouristAuto.yaml"));
        var repository = Assert.Single(manifest, l => l.StartsWith("repo_url: https://github.com/lumi-xiv/", StringComparison.Ordinal))["repo_url: https://github.com/".Length..];

        Assert.Contains($"icon_url: https://raw.githubusercontent.com/{repository}/main/icon.png", manifest);
    }
}
