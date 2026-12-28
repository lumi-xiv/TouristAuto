using System.Linq;
using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class LandingSearchTests
{
    private static readonly Vector3 Goal = new(100, 20, -50);

    [Fact]
    public void Places_start_with_the_approach_then_go_around_the_goal()
    {
        var approach = new Vector3(110, 40, -45);
        var places = LandingSearch.Places(Goal, approach);

        Assert.Equal(approach, places[0]);
        Assert.All(places.Skip(1), p => Assert.InRange(SpotCheck.Horizontal(p, Goal), 1.9f, 30.1f));
        Assert.All(places.Skip(1), p => Assert.Equal(Goal.Y, p.Y));
        // Every side, close to the goal and far from it.
        Assert.Contains(places, p => p.X > Goal.X + 25);
        Assert.Contains(places, p => p.X < Goal.X - 25);
        Assert.Contains(places, p => p.Z > Goal.Z + 25);
        Assert.Contains(places, p => p.Z < Goal.Z - 25);
    }

    [Fact]
    public void Places_without_an_approach_are_only_around_the_goal() =>
        Assert.DoesNotContain(LandingSearch.Places(Goal, null), p => SpotCheck.Horizontal(p, Goal) > 30.1f);

    [Fact]
    public void Nearest_keeps_the_closest_floors_apart_from_each_other()
    {
        var floors = Enumerable.Range(1, 90).Select(i => Goal + new Vector3(i, 0, 0)).Reverse();

        var nearest = LandingSearch.Nearest(floors, Goal, null);

        Assert.Equal(LandingSearch.MaxPaths, nearest.Count);
        Assert.Equal(Goal + new Vector3(1, 0, 0), nearest[0]);
        Assert.Equal(Goal + new Vector3(4, 0, 0), nearest[1]);
    }

    [Fact]
    public void Nearest_prefers_the_same_level_to_the_foot_of_the_cliff()
    {
        var level = Goal + new Vector3(12, 0, 0);
        var below = Goal + new Vector3(2, -10, 0);

        Assert.Equal([level, below], LandingSearch.Nearest([below, level], Goal, null));
    }

    [Fact]
    public void Nearest_starts_with_the_approach_even_far_above() // vista 50: the top of the cliff, 24y higher
    {
        var top = Goal + new Vector3(15, 24, 0);
        var floors = Enumerable.Range(1, 60).Select(i => Goal + new Vector3(4 * i, -20, 0)).Append(top + new Vector3(0.3f, -0.2f, 0));

        var nearest = LandingSearch.Nearest(floors, Goal, approach: top);

        Assert.Equal(top + new Vector3(0.3f, -0.2f, 0), nearest[0]);
        Assert.Equal(Goal + new Vector3(4, -20, 0), nearest[1]);
        Assert.Equal(LandingSearch.MaxPaths, nearest.Count);
    }

    [Fact]
    public void A_floor_farther_than_the_best_walk_is_not_worth_a_look()
    {
        Assert.True(LandingSearch.CanBeat(Goal + new Vector3(9, 0, 0), Goal, 10));
        Assert.False(LandingSearch.CanBeat(Goal + new Vector3(11, 0, 0), Goal, 10));
    }

    [Theory]
    [InlineData(0.5f, 0.3f, true)]
    [InlineData(5f, 0f, false)]
    [InlineData(0f, 4f, false)]
    public void A_flight_must_end_at_its_goal(float beside, float above, bool arrives) =>
        Assert.Equal(arrives, LandingSearch.Arrives([Goal + new Vector3(50, 30, 0), Goal + new Vector3(beside, above, 0)], Goal));

    [Theory] // vista 45: the fall starts 12y after the aetheryte
    [InlineData(6f, true)]
    [InlineData(4f, false)] // a step aside before mounting
    public void Walking_off_instead_of_flying_is_seen_at_once(float moved, bool walksOff)
    {
        var watch = new WalkOffWatch();
        Assert.False(watch.Sample(Goal + new Vector3(300, 0, 0), Goal, busy: false));

        Assert.Equal(walksOff, watch.Sample(Goal + new Vector3(300 - moved, 0, 0), Goal, busy: false));
    }

    [Fact]
    public void Walking_the_last_yalms_is_fine()
    {
        var watch = new WalkOffWatch();
        watch.Sample(Goal + new Vector3(18, 0, 0), Goal, busy: false);

        Assert.False(watch.Sample(Goal + new Vector3(10, 0, 0), Goal, busy: false));
    }

    [Fact]
    public void Landing_beside_a_ferryman_far_from_the_vista_is_not_walking_off() // vista 31: cut in the middle of his question
    {
        var watch = new WalkOffWatch();
        watch.Sample(Goal + new Vector3(900, 0, 0), Goal, busy: false);
        for (var x = 899; x >= 600; x -= 10)
        {
            Assert.False(watch.Sample(Goal + new Vector3(x, 0, 0), Goal, busy: true)); // on the mount
        }

        Assert.False(watch.Sample(Goal + new Vector3(600, 0, 0), Goal, busy: false)); // off the mount
        Assert.False(watch.Sample(Goal + new Vector3(597, 0, 0), Goal, busy: false)); // up to him
        Assert.False(watch.Sample(Goal + new Vector3(597, 0, 0), Goal, busy: true)); // talking
    }

    [Fact]
    public void A_teleport_within_the_zone_is_not_walking_off()
    {
        var watch = new WalkOffWatch();
        watch.Sample(Goal + new Vector3(900, 0, 0), Goal, busy: false);

        Assert.False(watch.Sample(Goal + new Vector3(400, 0, 0), Goal, busy: false));
        Assert.True(watch.Sample(Goal + new Vector3(394, 0, 0), Goal, busy: false));
    }

    [Fact]
    public void The_known_approach_is_the_first_place_to_land() // vista 63: a shorter walk, but no mount stays there
    {
        var approach = Goal + new Vector3(6, -4, 0);
        var known = new LandingPlace(approach + new Vector3(0.1f, 0, 0), 9, Beside: false);
        var shorter = new LandingPlace(Goal + new Vector3(4, 0, 4), 7, Beside: false);
        var longer = new LandingPlace(Goal + new Vector3(12, 0, 0), 12, Beside: false);
        var beside = new LandingPlace(Goal + new Vector3(1, 0, 0), 1, Beside: true);

        Assert.Equal([known, shorter, longer], LandingSearch.Rank([longer, beside, shorter, known], approach));
        Assert.Equal([shorter, longer, beside], LandingSearch.Rank([beside, longer, shorter], null));
    }

    [Fact]
    public void No_flight_arrives_nowhere() => Assert.False(LandingSearch.Arrives([], Goal));

    [Fact]
    public void Cost_is_the_length_of_the_walk()
    {
        var path = new[] { Goal + new Vector3(10, 0, 0), Goal + new Vector3(4, 0, 0), Goal };

        Assert.Equal(10f, LandingSearch.Cost(path, Goal)!.Value, 3);
    }

    [Fact]
    public void Cost_is_higher_with_a_fall_than_with_a_slope()
    {
        var slope = new[] { Goal + new Vector3(12, 6, 0), Goal };
        var fall = new[] { Goal + new Vector3(12, 6, 0), Goal + new Vector3(1, 6, 0), Goal };

        Assert.True(LandingSearch.Cost(fall, Goal) > LandingSearch.Cost(slope, Goal) + 10);
    }

    [Fact]
    public void A_path_that_hurts_too_much_is_refused() // vista 45: 22 yalms, 45% of the HP
    {
        var path = new[] { Goal + new Vector3(12, 22, 0), Goal + new Vector3(3, 22, 0), Goal };

        Assert.Null(LandingSearch.Cost(path, Goal));
    }

    [Theory]
    [InlineData(1.3f, 0f)]
    [InlineData(0f, 1.8f)]
    public void A_path_that_ends_beside_the_goal_is_refused(float beside, float above)
    {
        var path = new[] { Goal + new Vector3(10, 0, 0), Goal + new Vector3(beside, above, 0) };

        Assert.Null(LandingSearch.Cost(path, Goal));
    }

    [Fact]
    public void No_path_or_an_endless_one_is_refused()
    {
        Assert.Null(LandingSearch.Cost([], Goal));
        Assert.Null(LandingSearch.Cost([Goal + new Vector3(200, 0, 0), Goal], Goal));
    }

    [Fact]
    public void A_few_steps_from_the_zone_need_no_path() // vista 39: 1.1y beside, 0.42y too low
    {
        var zone = new VistaZone(Goal, new Vector3(0.3f, 1, 0.3f), 0, default);

        Assert.True(LandingSearch.IsBeside(zone, Goal + new Vector3(1.4f, -1.4f, 0)));
        Assert.False(LandingSearch.IsBeside(zone, Goal + new Vector3(3, 0, 0)));
        Assert.False(LandingSearch.IsBeside(zone, Goal + new Vector3(0, -3, 0)));
        Assert.False(LandingSearch.IsBeside(null, Goal));
    }

    [Fact]
    public void The_goal_area_is_the_centre_and_a_ring_within_its_radius()
    {
        var area = LandingSearch.Around(Goal, 1f);

        Assert.Equal(Goal, area[0]);
        Assert.Equal(9, area.Count);
        Assert.All(area, p => Assert.True(Vector3.Distance(p, Goal) < 1f));
    }
}
