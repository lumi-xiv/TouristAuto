using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public sealed class PositionStoreTests : IDisposable
{
    private const string OneSaved = """{ "vistas": { "22": { "position": [1.5, 2, 3] } } }""";

    private readonly string _directory = Directory.CreateTempSubdirectory("touristauto-positions-").FullName;

    private string File1 => Path.Combine(_directory, "positions.json");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Positions_are_found_again_after_a_restart()
    {
        var store = new PositionStore(File1);
        Assert.Null(store.Set(22, new Vector3(1.5f, 2, 3)));
        Assert.Null(store.Set(35, new Vector3(4, 5, 6)));
        Assert.Null(store.Remove(35));

        var again = new PositionStore(File1);

        Assert.Null(again.Problem);
        Assert.Equal(1, again.Count);
        Assert.Equal(new Vector3(1.5f, 2, 3), again.Get(22));
        Assert.Null(again.Get(35));
    }

    [Fact]
    public void A_broken_file_is_set_aside()
    {
        File.WriteAllText(File1, "{ oops");

        var store = new PositionStore(File1);

        Assert.NotNull(store.Problem);
        Assert.Equal(0, store.Count);
        var aside = Assert.Single(Directory.GetFiles(_directory, "positions.json.invalid-*"));
        Assert.Equal("{ oops", File.ReadAllText(aside));
        Assert.Null(store.Set(35, Vector3.One));
        Assert.Equal(1, new PositionStore(File1).Count);
    }

    [Fact]
    public void A_file_held_by_another_program_stays_in_place()
    {
        File.WriteAllText(File1, OneSaved);
        PositionStore store;
        using (new FileStream(File1, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store = new PositionStore(File1); // does not throw
            Assert.NotNull(store.Problem);
            Assert.NotNull(store.Set(35, Vector3.One)); // told, not written
        }

        Assert.Equal(OneSaved, File.ReadAllText(File1));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void Once_released_the_file_is_read_before_it_is_written()
    {
        File.WriteAllText(File1, OneSaved);
        PositionStore store;
        using (new FileStream(File1, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store = new PositionStore(File1);
        }

        Assert.Null(store.Set(35, Vector3.One));

        var again = new PositionStore(File1);
        Assert.Equal(new Vector3(1.5f, 2, 3), again.Get(22)); // not lost
        Assert.Equal(Vector3.One, again.Get(35));
    }
}
