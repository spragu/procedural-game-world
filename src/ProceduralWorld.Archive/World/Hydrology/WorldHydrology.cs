using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.World.Hydrology;

public sealed record WorldLake(int Id, TilePosition Anchor, int TileCount, float SurfaceElevation,
    IReadOnlyList<TilePosition> Outlets);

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
    int StreamTiles);
