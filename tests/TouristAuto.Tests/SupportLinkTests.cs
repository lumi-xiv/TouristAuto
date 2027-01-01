using System.Runtime.CompilerServices;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class SupportLinkTests
{
    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path]));

    private static string Root([CallerFilePath] string thisFile = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    [Fact]
    public void The_plugin_and_github_lead_to_the_same_page()
    {
        var name = SupportLink.Url.Split('/')[^1];

        Assert.Equal($"https://ko-fi.com/{name}", SupportLink.Url);
        Assert.Equal($"ko_fi: {name}", Read(".github", "FUNDING.yml").Trim());
        Assert.Contains($"({SupportLink.Url})", Read("README.md"));
    }
}
