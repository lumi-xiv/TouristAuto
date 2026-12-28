using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class AethernetChoiceTests
{
    // Kugane, positions from the game data (X and Z).
    private static readonly AetheryteSpot Plaza = Spot(111, "Kugane Aetheryte Plaza", 47f, -37f, isMain: true);
    private static readonly AetheryteSpot Shiokaze = Spot(112, "Shiokaze Hostelry", -72.5f, -78f);
    private static readonly AetheryteSpot Bokairo = Spot(116, "Bokairo Inn", -77f, -162f);
    private static readonly AetheryteSpot Rakuza = Spot(119, "Rakuza District", 25f, -154f);
    private static readonly AetheryteSpot[] Shards = [Shiokaze, Bokairo, Rakuza];

    private static readonly Vector2 Start165 = new(-71.4f, -163.6f);
    private static readonly Vector2 Start168 = new(-41.7f, -36.7f);

    private static AetheryteSpot Spot(uint id, string name, float x, float z, bool isMain = false) =>
        new(id, 628, name, new Vector2(x, z), isMain, 7);

    [Fact]
    public void Shard_next_to_the_player_is_faster_than_a_teleport()
    {
        // 24/12/2026: 43 s on foot, about 34 s with the teleport.
        var trip = AethernetChoice.Fastest(Start165, Start168, Plaza, Shards, [Bokairo]);

        Assert.Null(trip.Teleport);
        Assert.Equal(Bokairo, trip.From);
        Assert.Equal(Shiokaze, trip.To);
        Assert.InRange(trip.Seconds, 18f, 25f);
    }

    [Fact]
    public void Aethernet_can_lead_to_the_main_aetheryte()
    {
        var trip = AethernetChoice.Fastest(Start165, new Vector2(50f, -30f), Plaza, Shards, [Bokairo]);

        Assert.Equal((null, Bokairo, Plaza), (trip.Teleport, trip.From, trip.To));
    }

    [Fact]
    public void Next_to_the_main_aetheryte_no_teleport_is_needed()
    {
        var trip = AethernetChoice.Fastest(new Vector2(51f, -46f), Start165, Plaza, Shards, [Plaza]);

        Assert.Equal((null, Plaza, Bokairo), (trip.Teleport, trip.From, trip.To));
    }

    [Fact]
    public void Teleport_is_used_when_no_shard_is_in_sight()
    {
        var trip = AethernetChoice.Fastest(new Vector2(-113f, 155f), Start165, Plaza, Shards, []);

        Assert.Equal(Plaza, trip.Teleport);
        Assert.Null(trip.From);
        Assert.Equal(Bokairo, trip.To);
    }

    [Fact]
    public void Without_the_aethernet_the_teleport_goes_alone()
    {
        var trip = AethernetChoice.Fastest(Start165, Start168, Plaza, [], []);

        Assert.Equal(Plaza, trip.Teleport);
        Assert.Null(trip.To);
    }

    [Fact]
    public void Short_trips_are_walked()
    {
        // #165 again after a fall, with its shard in sight.
        var trip = AethernetChoice.Fastest(new Vector2(-60f, -180f), Start165, Plaza, Shards, [Bokairo]);

        Assert.True(trip.IsWalk);
    }

    [Fact]
    public void A_free_shard_wins_over_a_teleport_that_is_hardly_faster()
    {
        // 33y to the shard: 9 s, then the aethernet, against the 8 s of the teleport and the same aethernet.
        var here = Bokairo.PositionXz + new Vector2(0f, -33f);
        var trip = AethernetChoice.Fastest(here, Start168, Plaza, Shards, [Bokairo]);

        Assert.Equal((null, Bokairo, Shiokaze), (trip.Teleport, trip.From, trip.To));
    }

    [Fact]
    public void A_city_part_without_its_own_aetheryte_still_has_its_shards()
    {
        // Old Gridania and the like: a teleport would lead out of the zone.
        var trip = AethernetChoice.Fastest(Start165, Start168, main: null, Shards, [Bokairo]);
        Assert.Equal((null, Bokairo, Shiokaze), (trip.Teleport, trip.From, trip.To));

        Assert.True(AethernetChoice.Fastest(Start165, Start168, main: null, Shards, []).IsWalk);
    }

    // Coming from another zone: distances from the main aetheryte, then the closest shard, to the start of each route.
    [Theory]
    [InlineData(173f, 6f, true)] // #165: Bokairo Inn
    [InlineData(89f, 51f, true)] // #168: Shiokaze Hostelry, about 10 s of walking for 5 s of aethernet
    [InlineData(58f, 70f, false)] // #195: the shard is farther
    [InlineData(60f, 45f, false)]
    public void Aethernet_after_a_teleport_is_taken_when_it_is_faster(float fromAetheryte, float fromShard, bool worth) =>
        Assert.Equal(worth, AethernetChoice.IsWorth(fromAetheryte, fromShard));

    [Theory]
    [InlineData(10f, true, true)] // Kugane: the teleport leads 10y from the aetheryte's marker
    [InlineData(30f, true, true)]
    [InlineData(31f, true, false)]
    [InlineData(10f, false, false)] // was already next to the aetheryte: the cast is not over
    public void Teleport_in_the_same_zone_is_over_near_the_aetheryte_after_a_loading_screen(float fromAetheryte, bool loaded, bool arrived) =>
        Assert.Equal(arrived, AethernetChoice.HasArrived(fromAetheryte, loaded));
}
