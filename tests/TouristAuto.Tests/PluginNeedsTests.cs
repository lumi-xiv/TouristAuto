using System.Linq;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class PluginNeedsTests
{
    private static PluginNeed Need(string name) => PluginNeeds.All.Single(n => n.InternalName == name);

    [Fact]
    public void Only_MappingTheRealm_is_required() =>
        Assert.Equal(["MappingTheRealm"], PluginNeeds.All.Where(n => n.Level == NeedLevel.Required).Select(n => n.InternalName));

    [Fact]
    public void MappingTheRealm_can_be_installed() =>
        Assert.Equal(["https://love.puni.sh/ment.json"], Need("MappingTheRealm").Repositories);

    [Fact]
    public void State_tells_missing_disabled_and_ready()
    {
        var need = Need("Lifestream");
        Assert.Equal(NeedState.Missing, PluginNeeds.StateOf(need, [("MappingTheRealm", true)]));
        Assert.Equal(NeedState.Disabled, PluginNeeds.StateOf(need, [("Lifestream", false)]));
        Assert.Equal(NeedState.Ready, PluginNeeds.StateOf(need, [("Lifestream", true)]));
    }

    [Fact]
    public void One_loaded_copy_is_enough() => // a development copy beside the installed one
        Assert.Equal(NeedState.Ready, PluginNeeds.StateOf(Need("Lifestream"), [("Lifestream", false), ("Lifestream", true)]));

    [Fact]
    public void Travel_is_blocked_only_by_a_required_plugin()
    {
        Assert.True(PluginNeeds.BlocksTravel([("Lifestream", true), ("NotificationMaster", true)]));
        Assert.True(PluginNeeds.BlocksTravel([("MappingTheRealm", false)]));
        Assert.False(PluginNeeds.BlocksTravel([("MappingTheRealm", true)]));
    }

    /// <summary>Declared obsolete by its author on 30/12/2026: MappingTheRealm answers its calls when it is not there.</summary>
    [Fact]
    public void Nobody_is_told_to_install_vnavmesh() =>
        Assert.DoesNotContain(PluginNeeds.All, n => n.InternalName == "vnavmesh");
}
