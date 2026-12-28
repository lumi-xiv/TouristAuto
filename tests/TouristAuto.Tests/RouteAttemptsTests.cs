using System.Numerics;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class RouteAttemptsTests
{
    private static readonly RoutePart[] Parts = [Part("vista-168", 3), Part("vista-195", 4)];

    private static RoutePart Part(string name, int points) =>
        new(name, Enumerable.Range(0, points).Select(i => new RoutePoint(new Vector3(i, 0, 0), false)).ToList());

    private static void Expect(int reached, RouteEnd end, params (string Name, int? FailedAfter)[] expected) =>
        Assert.Equal(expected, RouteAttempts.Read(Parts, reached, end).Select(a => (a.Part.Name, a.FailedAfter)));

    [Fact]
    public void Arrived_counts_for_every_part() => Expect(7, RouteEnd.Done, ("vista-168", null), ("vista-195", null));

    [Fact]
    public void A_fall_in_the_first_part_counts_for_it_only() => Expect(2, RouteEnd.Failed, ("vista-168", 2));

    [Fact]
    public void A_fall_in_the_second_part_keeps_the_first_success() => Expect(5, RouteEnd.Failed, ("vista-168", null), ("vista-195", 2));

    [Fact]
    public void A_fall_between_the_parts_is_a_failure_of_the_second() => Expect(3, RouteEnd.Failed, ("vista-168", null), ("vista-195", 0));

    [Fact]
    public void A_failure_after_the_last_point_is_not_a_success() => Expect(7, RouteEnd.Failed, ("vista-168", null), ("vista-195", 4));

    [Fact]
    public void Stopped_in_the_second_part_keeps_only_the_first() => Expect(5, RouteEnd.NotCounted, ("vista-168", null));

    [Fact]
    public void Stopped_in_the_first_part_counts_nothing() => Expect(2, RouteEnd.NotCounted);

    [Theory]
    [InlineData(true, false, false, false, RouteEnd.Done)]
    [InlineData(false, true, false, false, RouteEnd.Failed)]
    [InlineData(false, true, true, false, RouteEnd.NotCounted)] // too slow, vnavmesh refused
    [InlineData(false, true, false, true, RouteEnd.NotCounted)] // teleported: looks like a fall
    [InlineData(true, false, false, true, RouteEnd.NotCounted)]
    [InlineData(false, false, false, false, RouteEnd.NotCounted)] // stopped
    public void Only_failures_of_the_route_itself_count(bool done, bool failed, bool outside, bool moved, RouteEnd expected) =>
        Assert.Equal(expected, RouteAttempts.EndOf(done, failed, outside, moved));
}
