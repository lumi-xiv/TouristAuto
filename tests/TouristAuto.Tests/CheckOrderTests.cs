using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class CheckOrderTests
{
    // Real zones: half sizes of #210, #5, #299 and #31 (cylinder).
    private static VistaZone Zone(float x, float y, float z, ZoneShape shape = ZoneShape.Box) => new(Vector3.Zero, new Vector3(x, y, z), 0, shape);

    [Fact]
    public void Wrong_positions_first_then_narrow_zones_then_the_others()
    {
        Assert.Equal(0, CheckOrder.Of(Zone(1.5631f, 2.1486f, 1.8198f), hasApproach: true));
        Assert.Equal(1, CheckOrder.Of(Zone(0.1522f, 0.2892f, 0.3178f), hasApproach: false));
        Assert.Equal(1, CheckOrder.Of(Zone(0.2114f, 1, 0.2114f, ZoneShape.Cylinder), hasApproach: false));
        Assert.Equal(2, CheckOrder.Of(Zone(1, 1, 1), hasApproach: false));
        Assert.Equal(2, CheckOrder.Of(null, hasApproach: false));
    }
}
