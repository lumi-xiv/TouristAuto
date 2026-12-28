using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class LandingAttemptsTests
{
    /// <summary>#047 Quarrymill, 26/12/2026: beside the ledge, one position per dismount asked.</summary>
    private static readonly Vector3[] BesideTheLedge =
    [
        new(196.49786f, 16.613739f, -17.916122f),
        new(196.49312f, 16.613012f, -17.924566f),
        new(196.4872f, 16.611782f, -17.935135f),
    ];

    private static readonly Vector3 Vista = new(196.65f, 17.1241f, -17.4916f);

    [Fact]
    public void Hanging_beside_a_ledge_is_seen_at_the_third_dismount()
    {
        var landing = new LandingAttempts();

        Assert.False(landing.IsHanging(BesideTheLedge[0], inFlight: true));
        Assert.False(landing.IsHanging(BesideTheLedge[1], inFlight: true));
        Assert.True(landing.IsHanging(BesideTheLedge[2], inFlight: true));
    }

    [Fact]
    public void Going_down_is_not_hanging()
    {
        var landing = new LandingAttempts();

        for (var second = 0; second < 6; second++)
        {
            Assert.False(landing.IsHanging(new Vector3(0, 30 - (second * 4), 0), inFlight: true));
        }
    }

    [Fact]
    public void Mounted_on_the_ground_is_not_hanging()
    {
        var landing = new LandingAttempts();

        for (var i = 0; i < 6; i++)
        {
            Assert.False(landing.IsHanging(Vista, inFlight: false));
        }
    }

    [Fact]
    public void Gives_up_after_two_new_landings()
    {
        var landing = new LandingAttempts();

        Assert.Equal(2, Enumerable.Range(0, 20).Count(_ => landing.IsHanging(Vista, inFlight: true)));
        landing.Reset();
        Assert.Equal(2, Enumerable.Range(0, 20).Count(_ => landing.IsHanging(Vista, inFlight: true)));
    }

    [Fact]
    public void Lands_again_from_right_above_the_spot_after_going_straight_up()
    {
        var path = LandingAttempts.PathAbove(BesideTheLedge[2], Vista);

        Assert.Equal([new Vector3(196.4872f, 20.1241f, -17.935135f), new Vector3(196.65f, 20.1241f, -17.4916f)], path);
    }

    [Fact]
    public void Never_goes_down_to_land_again()
    {
        var high = new Vector3(5, 40, 5);

        Assert.All(LandingAttempts.PathAbove(high, Vista), p => Assert.Equal(43, p.Y, 3));
    }
}
