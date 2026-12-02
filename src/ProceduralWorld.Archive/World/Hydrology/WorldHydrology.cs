using System.Text.Json.Serialization;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.World.Hydrology;

public sealed record WorldLake(int Id, TilePosition Anchor, int TileCount, float SurfaceElevation,
    IReadOnlyList<TilePosition> Outlets);
public sealed record WorldWaterfall(TilePosition Crest, TilePosition Pool, float Drop);
public sealed record NamedWorldFeature(string Name, TilePosition Position);

public sealed record WorldHydrology(
    IReadOnlyList<TilePosition> Headwaters,
    IReadOnlyList<TilePosition> Mouths,
    IReadOnlyList<TilePosition> Confluences,
    IReadOnlyList<WorldLake> Lakes,
    int OceanTiles,
    int RiverTiles,
    int LakeTiles,
    int LargestCatchmentTiles,
    int BreachedBasins,
    int StreamTiles)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WorldWaterfall>? Waterfalls { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<NamedWorldFeature>? RiverNames { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<NamedWorldFeature>? PeakNames { get; init; }
}
