using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class RouteTallyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 3, 0, 0, TimeSpan.Zero);

    private static List<RoutePoint> Points(float x = 1f, float runUp = 0.1f, bool standing = false) =>
    [
        new(new Vector3(x, 0, 0), false),
        new(new Vector3(2, 0, 0), true, Standing: standing, RunUp: runUp),
        new(new Vector3(5, 0, 0), false),
    ];

    [Fact]
    public void Same_points_once_written_have_the_same_fingerprint()
    {
        var route = new Route("vista-035", 180, Points(1.001f)) { Author = "Lumi", Checked = new RouteCheck("Lumi", new DateOnly(2026, 12, 24)) };
        var read = RouteFile.Parse(RouteFile.Serialize(route));

        Assert.Equal(RouteFile.Fingerprint(Points(1f)), RouteFile.Fingerprint(read.Points));
    }

    [Fact]
    public void A_moved_point_a_run_up_or_a_jump_kind_changes_the_fingerprint()
    {
        var before = RouteFile.Fingerprint(Points());

        Assert.NotEqual(before, RouteFile.Fingerprint(Points(x: 1.15f)));
        Assert.NotEqual(before, RouteFile.Fingerprint(Points(runUp: 0.15f)));
        Assert.NotEqual(before, RouteFile.Fingerprint(Points(runUp: 0f, standing: true)));
    }

    [Fact]
    public void Tries_and_successes_add_up_and_are_saved()
    {
        var saves = 0;
        var tally = new RouteTally(new Dictionary<string, RouteTallyEntry>(), () => saves++);

        tally.Record("vista-035", Points(), null, Now);
        tally.Record("vista-035", Points(), 7, Now.AddMinutes(1));

        var entry = tally.For("vista-035", Points())!;
        Assert.Equal((2, 1, (int?)7), (entry.Tries, entry.Successes, entry.LastFailedAfter));
        Assert.Equal(Now.AddMinutes(1), entry.LastTry);
        Assert.Equal(2, saves);
    }

    [Fact]
    public void Other_points_start_again_from_zero()
    {
        var tally = new RouteTally(new Dictionary<string, RouteTallyEntry>(), () => { });
        tally.Record("vista-035", Points(), 7, Now);

        Assert.Null(tally.For("vista-035", Points(x: 1.15f)));

        tally.Record("vista-035", Points(x: 1.15f), null, Now);
        var entry = tally.For("vista-035", Points(x: 1.15f))!;
        Assert.Equal((1, 1, (int?)null), (entry.Tries, entry.Successes, entry.LastFailedAfter));
    }

    [Fact]
    public void An_unknown_route_or_an_empty_entry_was_never_tried()
    {
        var tally = new RouteTally(new Dictionary<string, RouteTallyEntry> { ["vista-035"] = new() }, () => { });

        Assert.Null(tally.For("vista-009", Points()));
        Assert.Null(tally.For("vista-035", Points()));
    }
}
