using System.Numerics;
using TouristAuto.Domain;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class TripEstimateTests
{
    [Fact]
    public void Starts_with_a_guess_shorter_in_the_same_zone()
    {
        var trips = new TripEstimate(new TripTimes(), () => { });

        Assert.Equal(TimeSpan.FromSeconds(45), trips.Of(sameZone: true));
        Assert.Equal(TimeSpan.FromSeconds(75), trips.Of(sameZone: false));
    }

    [Fact]
    public void A_long_tour_counts_the_mean_trip_and_the_pause_after_it()
    {
        var trips = new TripEstimate(new TripTimes(), () => { });

        Assert.Equal(TimeSpan.FromSeconds(10 * (60 + 3)), trips.OfTour(10, TimeSpan.FromSeconds(3)));
    }

    [Theory]
    [InlineData(20, "1 min")]
    [InlineData(13 * 60, "13 min")]
    [InlineData((59 * 60) + 40, "1 h")]
    [InlineData((4 * 3600) + (17 * 60), "4 h 15")]
    [InlineData((4 * 3600) + (58 * 60), "5 h")]
    [InlineData((2 * 3600) + (4 * 60), "2 h 05")]
    public void A_rough_duration_is_easy_to_read(int seconds, string text) =>
        Assert.Equal(text, DurationFormat.Rough(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Learns_a_fifth_of_each_measured_trip_and_saves()
    {
        var saves = 0;
        var times = new TripTimes();
        var trips = new TripEstimate(times, () => saves++);

        trips.Learn(sameZone: true, TimeSpan.FromSeconds(20));

        Assert.Equal(40, times.SameZone, 3);
        Assert.Equal(75, times.OtherZone, 3);
        Assert.Equal(1, saves);
    }

    [Theory]
    [InlineData(1, 38)] // counts as 10 s
    [InlineData(4000, 96)] // counts as 300 s
    public void One_odd_trip_does_not_ruin_the_estimate(double measured, double expected)
    {
        var times = new TripTimes();
        new TripEstimate(times, () => { }).Learn(sameZone: true, TimeSpan.FromSeconds(measured));

        Assert.Equal(expected, times.SameZone, 3);
    }

    [Fact]
    public void A_route_takes_its_length_plus_its_jumps()
    {
        RoutePoint[] route = [new(new Vector3(0, 0, 0), Jump: false), new(new Vector3(12, 0, 0), Jump: true), new(new Vector3(12, 0, 6), Jump: false)];

        Assert.Equal(3.75, TripEstimate.OfRoute(route).TotalSeconds, 3);
        Assert.Equal(TimeSpan.Zero, TripEstimate.OfRoute([]));
    }
}
