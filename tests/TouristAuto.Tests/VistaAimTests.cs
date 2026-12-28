using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class VistaAimTests
{
    private static readonly VistaZone Zone = new(new(100, 11, 100), Vector3.One, 0, ZoneShape.Box);
    private static readonly Vector3 Inside = new(100.5f, 10.2f, 100);
    private static readonly Vector3 AlsoInside = new(99.5f, 10.2f, 100);
    private static readonly Vector3 Outside = new(120, 10, 100);
    private static readonly Vector3 AlsoOutside = new(100, 30, 100);

    [Fact]
    public void Without_a_correction_the_goal_is_the_vista_point() =>
        Assert.Equal(new VistaAim(Zone.Center, null), VistaAim.For(Zone, Zone.Center, null, null));

    [Fact]
    public void The_position_of_the_player_wins_when_it_is_in_the_zone() =>
        Assert.Equal(new VistaAim(AlsoInside, null), VistaAim.For(Zone, Zone.Center, Inside, AlsoInside));

    [Fact]
    public void A_position_out_of_the_zone_is_only_an_approach()
    {
        Assert.Equal(new VistaAim(Zone.Center, Outside), VistaAim.For(Zone, Zone.Center, Outside, null));
        Assert.Equal(new VistaAim(Inside, AlsoOutside), VistaAim.For(Zone, Zone.Center, Inside, AlsoOutside));
        Assert.Equal(new VistaAim(Zone.Center, AlsoOutside), VistaAim.For(Zone, Zone.Center, Outside, AlsoOutside));
    }

    [Fact]
    public void Without_a_known_zone_nothing_changes()
    {
        Assert.Equal(new VistaAim(Outside, null), VistaAim.For(null, Zone.Center, Inside, Outside));
        Assert.Equal(new VistaAim(Outside, null), VistaAim.For(null, Zone.Center, Outside, null));
        Assert.Equal(new VistaAim(Zone.Center, null), VistaAim.For(null, Zone.Center, null, null));
    }

    [Fact]
    public void Shipped_positions_out_of_their_zone_are_the_known_ones()
    {
        // 17 positions of TouristMod are near the vista, not at it. A new one here is a mistake in vistas.jsonc.
        var zones = Zones();
        var approaches = Vistas().Where(v => v.Value.Position is not null)
            .Where(v => VistaAim.For(zones[v.Key], zones[v.Key].Center, v.Value.Position, null).Approach is not null)
            .Select(v => v.Key).Order();

        Assert.Equal([22, 36, 38, 39, 45, 50, 63, 66, 69, 70, 140, 162, 209, 210, 212, 251, 254], approaches);
    }

    [Fact]
    public void Shipped_routes_end_in_the_zone()
    {
        var zones = Zones();
        foreach (var (number, vista) in Vistas())
        {
            if (vista.JumpPuzzle?.Route is { } route)
            {
                Assert.True(zones[number].Problem(route[^1].At) is null, $"#{number}: {zones[number].Problem(route[^1].At)}");
            }
        }
    }

    private static IReadOnlyDictionary<int, VistaOverride> Vistas() =>
        VistaOverrides.Parse(File.ReadAllText(Path.Combine(Here(), "..", "..", "src", "TouristAuto", "Data", "vistas.jsonc")));

    private static Dictionary<int, VistaZone> Zones() =>
        File.ReadLines(Path.Combine(Here(), "Data", "zones.csv")).Skip(2).Select(line => line.Split(';')).ToDictionary(
            c => int.Parse(c[0], CultureInfo.InvariantCulture),
            c => new VistaZone(Vector(c, 2), Vector(c, 5), Number(c[8]), Enum.Parse<ZoneShape>(c[1])));

    private static Vector3 Vector(string[] cells, int first) => new(Number(cells[first]), Number(cells[first + 1]), Number(cells[first + 2]));

    private static float Number(string cell) => float.Parse(cell, CultureInfo.InvariantCulture);

    private static string Here([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
}
