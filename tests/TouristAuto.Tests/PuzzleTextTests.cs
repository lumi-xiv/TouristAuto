using TouristAuto.Domain;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class PuzzleTextTests
{
    [Fact]
    public void A_local_route_is_shown_with_its_size()
    {
        Assert.Equal("by Lumi, checked 21/12/2026 (local, 17 points, 8 jumps)",
            PuzzleText.Route(35, RouteSource.Local, 17, 8, "by Lumi, checked 21/12/2026"));
    }

    [Fact]
    public void A_built_in_route_is_shown_with_its_size()
    {
        Assert.Equal("by Lumi, not checked yet (built-in, 32 points, 9 jumps)",
            PuzzleText.Route(35, RouteSource.BuiltIn, 32, 9, "by Lumi, not checked yet"));
    }

    [Fact]
    public void A_puzzle_without_route_says_how_to_record_one()
    {
        Assert.Equal("no route yet (/tauto record 168)", PuzzleText.Route(168, RouteSource.None, 0, 0, null));
    }
}
