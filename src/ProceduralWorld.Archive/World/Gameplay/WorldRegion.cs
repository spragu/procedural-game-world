using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.World.Gameplay;

public enum RegionTheme : byte
{
    TidalFoundry,
    GlassBarrens,
    RootboundArchive,
    HighlandRemnant,
}

public sealed record WorldRegion(
    ushort Id,
    string Name,
    RegionTheme Theme,
    TilePosition Anchor,
    int TileCount,
    float AverageDanger,
    IReadOnlyList<ushort> Neighbors)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SiteDensityWeight { get; init; }
}
