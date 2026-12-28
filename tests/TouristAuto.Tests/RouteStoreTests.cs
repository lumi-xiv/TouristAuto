using System;
using System.IO;
using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public sealed class RouteStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "touristauto-routes-" + Guid.NewGuid().ToString("N"));

    private static Route Make(string name, uint territory, float x) =>
        new(name, territory, [new RoutePoint(new Vector3(x, 0, 0), false), new RoutePoint(new Vector3(x + 1, 0, 0), true)]);

    private static readonly Route BuiltIn = Make("vista-035", 180, 1);

    private RouteStore Store(Route? builtIn = null) =>
        new(_directory, name => name == (builtIn ?? BuiltIn).Name ? builtIn ?? BuiltIn : null);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Without_a_local_file_the_built_in_route_is_used()
    {
        var found = Store().Get("vista-035", 180);
        Assert.Equal(RouteSource.BuiltIn, found.Source);
        Assert.Same(BuiltIn, found.Route);
        Assert.Null(found.Error);
    }

    [Fact]
    public void A_local_file_replaces_the_built_in_route()
    {
        var store = Store();
        store.Save(Make("vista-035", 180, 50));
        var found = store.Get("vista-035", 180);
        Assert.Equal(RouteSource.Local, found.Source);
        Assert.Equal(50, found.Route!.Points[0].At.X);
        Assert.Null(found.Error);
    }

    [Fact]
    public void A_broken_local_file_falls_back_with_an_error()
    {
        var store = Store();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.PathOf("vista-035"), "{ oops");
        var found = store.Get("vista-035", 180);
        Assert.Equal(RouteSource.BuiltIn, found.Source);
        Assert.Same(BuiltIn, found.Route);
        Assert.Contains("vista-035.json", found.Error);
    }

    [Fact]
    public void A_local_file_of_another_zone_falls_back_with_an_error()
    {
        var store = Store();
        store.Save(Make("vista-035", 999, 50));
        var found = store.Get("vista-035", 180);
        Assert.Equal(RouteSource.BuiltIn, found.Source);
        Assert.Contains("180", found.Error);
        Assert.Contains("999", found.Error);
    }

    [Fact]
    public void A_local_file_named_otherwise_inside_falls_back_with_an_error()
    {
        var store = Store();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.PathOf("vista-035"), RouteFile.Serialize(Make("vista-036", 180, 50)));
        var found = store.Get("vista-035", 180);
        Assert.Equal(RouteSource.BuiltIn, found.Source);
        Assert.Contains("vista-036", found.Error);
    }

    [Fact]
    public void A_local_route_without_built_in_is_used()
    {
        var store = Store();
        store.Save(Make("vista-168", 156, 7));
        var found = store.Get("vista-168", 156);
        Assert.Equal(RouteSource.Local, found.Source);
        Assert.Equal(7, found.Route!.Points[0].At.X);
    }

    [Fact]
    public void Local_names_lists_only_route_files()
    {
        var store = Store();
        store.Save(Make("vista-035", 180, 1));
        store.Save(Make("vista-035", 180, 2)); // leaves a .bak
        File.WriteAllText(Path.Combine(_directory, "Notes.json"), "{}");

        Assert.Equal(["vista-035"], store.LocalNames());
    }

    [Fact]
    public void Without_a_folder_there_is_no_local_name() => Assert.Empty(Store().LocalNames());

    [Fact]
    public void Nothing_found_gives_source_none()
    {
        var found = Store().Get("vista-001", 1);
        Assert.Equal(RouteSource.None, found.Source);
        Assert.Null(found.Route);
        Assert.Null(found.Error);
    }

    [Fact]
    public void Saving_keeps_the_previous_version_as_bak()
    {
        var store = Store();
        store.Save(Make("vista-035", 180, 10));
        var first = File.ReadAllText(store.PathOf("vista-035"));
        store.Save(Make("vista-035", 180, 20));
        Assert.Equal(first, File.ReadAllText(store.PathOf("vista-035") + ".bak"));
        Assert.Equal(20, store.Get("vista-035", 180).Route!.Points[0].At.X);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void Reverting_renames_the_local_file_to_bak()
    {
        var store = Store();
        store.Save(Make("vista-035", 180, 10));
        Assert.True(store.HasLocal("vista-035"));
        Assert.True(store.RevertToBuiltIn("vista-035"));
        Assert.False(store.HasLocal("vista-035"));
        Assert.True(File.Exists(store.PathOf("vista-035") + ".bak"));
        Assert.Equal(RouteSource.BuiltIn, store.Get("vista-035", 180).Source);
        Assert.False(store.RevertToBuiltIn("vista-035"));
    }

    // Vista 168, 21/12/2026 22:23:25: "Back to built-in" on a route with no built-in version left no route at all.
    [Fact]
    public void A_route_without_a_built_in_version_is_never_set_aside()
    {
        var store = Store();
        store.Save(Make("vista-168", 628, 10));

        Assert.False(store.HasBuiltIn("vista-168"));
        Assert.True(store.HasBuiltIn("vista-035"));
        Assert.False(store.RevertToBuiltIn("vista-168"));
        Assert.True(store.HasLocal("vista-168"));
        Assert.False(File.Exists(store.PathOf("vista-168") + ".bak"));
        Assert.Equal(RouteSource.Local, store.Get("vista-168", 628).Source);
    }

    [Fact]
    public void A_change_on_disk_is_seen_at_the_next_get()
    {
        var store = Store();
        store.Save(Make("vista-035", 180, 10));
        Assert.Equal(10, store.Get("vista-035", 180).Route!.Points[0].At.X);
        store.Save(Make("vista-035", 180, 30));
        Assert.Equal(30, store.Get("vista-035", 180).Route!.Points[0].At.X);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("A")]
    [InlineData("")]
    [InlineData("a b")]
    public void Unsafe_names_are_refused(string name)
    {
        Assert.Throws<ArgumentException>(() => Store().PathOf(name));
    }

    [Fact]
    public void A_route_saved_since_it_was_read_is_noticed()
    {
        var store = Store();
        var builtIn = store.Get("vista-035", 180);
        Assert.True(store.IsCurrent("vista-035", 180, builtIn));

        store.Save(Make("vista-035", 180, 50));
        Assert.False(store.IsCurrent("vista-035", 180, builtIn));

        var local = store.Get("vista-035", 180);
        Assert.True(store.IsCurrent("vista-035", 180, local));
        store.Save(Make("vista-035", 180, 60));
        Assert.False(store.IsCurrent("vista-035", 180, local));
    }

    [Fact]
    public void A_route_that_cannot_be_written_is_told_and_can_be_tried_again()
    {
        var store = Store();
        store.Save(Make("vista-035", 180, 50));
        using (new FileStream(store.PathOf("vista-035"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.NotNull(store.TrySave(Make("vista-035", 180, 60)));
        }

        Assert.Equal(50, store.Get("vista-035", 180).Route!.Points[0].At.X);
        Assert.Null(store.TrySave(Make("vista-035", 180, 60)));
        Assert.Equal(60, store.Get("vista-035", 180).Route!.Points[0].At.X);
    }
}
