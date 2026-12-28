using System.Numerics;

namespace TouristAuto.Domain;

/// <summary>An aetheryte (main one, or aethernet shard) and its world position on the X/Z plane.</summary>
public sealed record AetheryteSpot(uint AetheryteId, uint TerritoryId, string Name, Vector2 PositionXz, bool IsMain, byte AethernetGroup);
