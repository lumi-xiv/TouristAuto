using System.Linq;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class PluginNeedsTests
{
    private static PluginNeed Need(string name) => PluginNeeds.All.Single(n => n.InternalName == name);

    [Fact]
    public void MappingTheRealm_travels_and_vnavmesh_plays_the_puzzles() =>
        Assert.Equal(["MappingTheRealm", "vnavmesh"], PluginNeeds.All.Where(n => n.Level == NeedLevel.Required).Select(n => n.InternalName));

    [Fact]
    public void MappingTheRealm_can_be_installed() =>
        Assert.Equal(["https://love.puni.sh/ment.json"], Need("MappingTheRealm").Repositories);

    [Fact]
    public void State_tells_missing_disabled_and_ready()
    {
        var need = Need("vnavmesh");
        Assert.Equal(NeedState.Missing, PluginNeeds.StateOf(need, [("Lifestream", true)]));
        Assert.Equal(NeedState.Disabled, PluginNeeds.StateOf(need, [("vnavmesh", false)]));
        Assert.Equal(NeedState.Ready, PluginNeeds.StateOf(need, [("vnavmesh", true)]));
    }

    [Fact]
    public void One_loaded_copy_is_enough() => // a development copy beside the installed one
        Assert.Equal(NeedState.Ready, PluginNeeds.StateOf(Need("vnavmesh"), [("vnavmesh", false), ("vnavmesh", true)]));

    [Fact]
    public void Travel_is_blocked_only_by_a_required_plugin()
    {
        Assert.True(PluginNeeds.BlocksTravel([("Lifestream", true), ("NotificationMaster", true)]));
        Assert.True(PluginNeeds.BlocksTravel([("MappingTheRealm", true), ("vnavmesh", false)]));
        Assert.True(PluginNeeds.BlocksTravel([("vnavmesh", true)]));
        Assert.False(PluginNeeds.BlocksTravel([("MappingTheRealm", true), ("vnavmesh", true)]));
    }
}
