using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>How to reach a zone: teleport to <see cref="Teleport"/> if set, then take the aethernet to <see cref="Shard"/> if set.</summary>
/// <param name="ShardOptional">The teleport already leads to the zone: the aethernet only saves walking.</param>
/// <param name="TeleportOptional">The player is already in the zone: the teleport only saves walking.</param>
public sealed record TravelRoute(AetheryteSpot? Teleport, AetheryteSpot? Shard, bool ShardOptional = false, bool TeleportOptional = false);

/// <summary>
/// Positions of aetherytes and aethernet shards, from game data:
/// the shard's Level when it has one (e.g. the Dravanian Hinterlands gates), otherwise its map marker
/// (main aetheryte: DataType 3, key = aetheryte id; shard: DataType 4, key = AethernetName place name),
/// converted with world = (pixel - 1024) / (SizeFactor / 100) - Offset.
/// Checked 20/12/2026: Kugane marker gives (47, -37), the player lands at (51, -46) after teleporting.
/// 16 vistas are in a zone without a main aetheryte (Old Gridania, Limsa Upper Decks, Steps of Thal,
/// Dravanian Hinterlands): they are reached through the aethernet of the neighbouring city.
/// Several Aetheryte.Level references point to rows missing from the Level sheet (e.g. 2563690 for an Old
/// Gridania shard): those fall back to the map markers.
/// </summary>
public sealed class AetheryteLocator
{
    private const byte AetheryteMarker = 3;
    private const byte AethernetMarker = 4;

    /// <summary>A shard in sight is the one whose map marker is this close (Lifestream uses the same value).</summary>
    private const float SameShard = 10f;

    /// <summary>A shard farther up or down is probably on another floor, a long way by the stairs. A guess.</summary>
    private const float MaxShardHeight = 8f;

    private readonly Dictionary<uint, List<AetheryteSpot>> _byTerritory = [];
    private readonly Dictionary<byte, AetheryteSpot> _mainByGroup = [];

    public AetheryteLocator(IDataManager data)
    {
        var markers = data.GetSubrowExcelSheet<MapMarker>();
        foreach (var aetheryte in data.GetExcelSheet<Aetheryte>())
        {
            // "Invisible" shards are still aethernet destinations: the Idyllshire gates to the Dravanian
            // Hinterlands (91, 92) are flagged so (checked 20/12/2026). Only hidden main aetherytes are skipped.
            if (aetheryte.Territory.RowId == 0 || (aetheryte.Invisible && aetheryte.IsAetheryte))
            {
                continue;
            }

            if (!aetheryte.IsAetheryte && aetheryte.AethernetName.RowId == 0)
            {
                continue;
            }

            if (Locate(aetheryte, markers) is not { } position)
            {
                continue;
            }

            var name = aetheryte.IsAetheryte
                ? aetheryte.PlaceName.ValueNullable?.Name.ExtractText()
                : aetheryte.AethernetName.ValueNullable?.Name.ExtractText();
            var spot = new AetheryteSpot(aetheryte.RowId, aetheryte.Territory.RowId, name ?? $"#{aetheryte.RowId}", position,
                aetheryte.IsAetheryte, aetheryte.AethernetGroup);

            if (!_byTerritory.TryGetValue(spot.TerritoryId, out var list))
            {
                _byTerritory[spot.TerritoryId] = list = [];
            }

            list.Add(spot);
            if (spot.IsMain && spot.AethernetGroup != 0)
            {
                _mainByGroup.TryAdd(spot.AethernetGroup, spot);
            }
        }
    }

    /// <summary>
    /// Best route to <paramref name="target"/> in <paramref name="territoryId"/> using unlocked aetherytes only:
    /// the closest main aetheryte of the zone, then a shard of the same city when it saves enough walking; without a
    /// main aetheryte, the closest shard whose city aetheryte is unlocked.
    /// Returns null with a reason when the zone cannot be reached that way.
    /// </summary>
    public TravelRoute? RouteTo(uint territoryId, Vector3 target, Func<uint, bool> isUnlocked, out string? reason)
    {
        reason = null;
        if (!_byTerritory.TryGetValue(territoryId, out var spots))
        {
            reason = "no aetheryte or aethernet shard in this zone";
            return null;
        }

        var xz = new Vector2(target.X, target.Z);
        var byDistance = spots.OrderBy(s => Vector2.Distance(s.PositionXz, xz)).ToList();

        var main = byDistance.FirstOrDefault(s => s.IsMain && isUnlocked(s.AetheryteId));
        if (main is not null)
        {
            var closest = main.AethernetGroup == 0
                ? null
                : byDistance.FirstOrDefault(s => !s.IsMain && s.AethernetGroup == main.AethernetGroup && isUnlocked(s.AetheryteId));
            return closest is not null && AethernetChoice.IsWorth(Vector2.Distance(main.PositionXz, xz), Vector2.Distance(closest.PositionXz, xz))
                ? new TravelRoute(main, closest, ShardOptional: true)
                : new TravelRoute(main, null);
        }

        foreach (var shard in byDistance.Where(s => !s.IsMain))
        {
            if (_mainByGroup.TryGetValue(shard.AethernetGroup, out var city) && isUnlocked(city.AetheryteId) && isUnlocked(shard.AetheryteId))
            {
                return new TravelRoute(city, shard);
            }
        }

        reason = byDistance.Any(s => s.IsMain)
            ? "its aetheryte is not attuned yet"
            : "no attuned aethernet shard leads there (attune the city's shards first)";
        return null;
    }

    /// <summary>
    /// Fastest trip within the zone the player is already in, among walking, the aethernet from a shard in sight and a
    /// teleport. A zone without its own main aetheryte (Old Gridania...) has no teleport: it would lead out of the zone.
    /// </summary>
    /// <param name="inSight">Positions of the aetherytes and shards the game shows now.</param>
    /// <param name="useAethernet">False when Lifestream is missing.</param>
    /// <param name="from">Position of the shard to walk to, when the trip starts with one.</param>
    public CityTrip? TripWithin(uint territoryId, Vector3 here, Vector3 target, Func<uint, bool> isUnlocked,
        IEnumerable<Vector3> inSight, bool useAethernet, out Vector3? from)
    {
        from = null;
        var hereXz = Flat(here);
        var targetXz = Flat(target);
        var city = _byTerritory.GetValueOrDefault(territoryId, [])
            .Where(s => s.AethernetGroup != 0 && isUnlocked(s.AetheryteId))
            .OrderBy(s => Vector2.Distance(s.PositionXz, targetXz))
            .ToList();
        if (city.Count == 0)
        {
            return null;
        }

        var main = city.FirstOrDefault(s => s.IsMain);
        var shards = useAethernet ? city.Where(s => !s.IsMain && s.AethernetGroup == city[0].AethernetGroup).ToList() : [];
        var near = new Dictionary<AetheryteSpot, Vector3>();
        foreach (var position in inSight.Where(p => useAethernet && Math.Abs(p.Y - here.Y) <= MaxShardHeight))
        {
            if (city.FirstOrDefault(s => s.AethernetGroup == city[0].AethernetGroup
                                         && Vector2.Distance(s.PositionXz, Flat(position)) < SameShard) is { } spot)
            {
                near.TryAdd(spot, position);
            }
        }

        var trip = AethernetChoice.Fastest(hereXz, targetXz, main, shards, [.. near.Keys]);
        from = trip.From is { } start ? near[start] : null;
        return trip;
    }

    private static Vector2 Flat(Vector3 position) => new(position.X, position.Z);

    private static Vector2? Locate(Aetheryte aetheryte, SubrowExcelSheet<MapMarker> markers)
    {
        foreach (var level in aetheryte.Level)
        {
            if (level.RowId != 0 && level.ValueNullable is { } l && l.Territory.RowId == aetheryte.Territory.RowId)
            {
                return new Vector2(l.X, l.Z);
            }
        }

        // Shards have Map = 0, and row 0 of the Map sheet exists (MapMarkerRange 0): treat it as "no map" and use
        // the zone's map, or no shard of Old Gridania, Limsa Upper Decks or Steps of Thal is ever found (20/12/2026).
        var map = aetheryte.Map.RowId != 0
            ? aetheryte.Map.ValueNullable
            : aetheryte.Territory.ValueNullable?.Map.ValueNullable;
        if (map is not { } m || !markers.TryGetRow(m.MapMarkerRange, out var subrows))
        {
            return null;
        }

        foreach (var marker in subrows)
        {
            var match = aetheryte.IsAetheryte
                ? marker.DataType == AetheryteMarker && marker.DataKey.RowId == aetheryte.RowId
                : marker.DataType == AethernetMarker && marker.DataKey.RowId == aetheryte.AethernetName.RowId;
            if (match)
            {
                var scale = m.SizeFactor / 100f;
                return new Vector2(((marker.X - 1024) / scale) - m.OffsetX, ((marker.Y - 1024) / scale) - m.OffsetY);
            }
        }

        return null;
    }
}
