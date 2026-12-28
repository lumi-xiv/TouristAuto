using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public sealed class FileAsideTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("touristauto-aside-").FullName;

    private string File1 => Path.Combine(_directory, "settings.json");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void The_copy_keeps_the_unreadable_file_and_the_original_stays()
    {
        File.WriteAllText(File1, "{ oops");

        Assert.True(FileAside.Copy(File1, new DateTime(2026, 12, 28, 2, 5, 9), out var copy));

        Assert.Equal("settings.json.invalid-20261228-020509", Path.GetFileName(copy));
        Assert.Equal("{ oops", File.ReadAllText(copy!));
        Assert.True(File.Exists(File1));
    }

    [Fact]
    public void No_file_is_nothing_to_lose()
    {
        Assert.True(FileAside.Copy(File1, DateTime.Now, out var copy));
        Assert.Null(copy);
    }

    [Fact]
    public void A_file_held_by_another_program_is_not_copied()
    {
        File.WriteAllText(File1, "{}");
        using var held = new FileStream(File1, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.False(FileAside.Copy(File1, DateTime.Now, out var copy));
        Assert.Null(copy);
    }
}
