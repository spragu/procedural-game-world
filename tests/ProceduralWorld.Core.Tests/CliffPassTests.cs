using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class CliffPassTests
{
    [Fact]
    public void PassReconnectsACliffWallAndLeavesItsOtherEdgesBlocked()
    {
        var options = new WorldGenerationOptions
        {
            Size = new WorldSize(64f, 64f, 2f),
            Gameplay = new GameplayProfile(),
            Terraces = new CliffTerraces { OpenPasses = true },
        };
        var tiles = new WorldTile[options.Width * options.Height];
        var map = new WorldMap(options, tiles);
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                tiles[map.Index(x, y)] = x < 16
                    ? new(BiomeId.Grassland, .5f, 0, 0, 0, 0, 0, 0)
                    : new(BiomeId.RockyMountain, .625f, 0, 0, 0, 0, 0, 0);

        float radius = options.Gameplay.ArenaExitWidth / 2f;
        var original = ConnectivityMap.Build(TraversalPlanner.Build(map, options.Gameplay), radius);
        Assert.Equal(2, original.Areas.Count);

        CliffPassPlanner.OpenPasses(map, tiles, options.Gameplay, CancellationToken.None);

        var remaining = ConnectivityMap.Build(TraversalPlanner.Build(map, options.Gameplay), radius);
        Assert.Single(remaining.Areas);
        Assert.True(remaining.AreaAt(8, 16) > 0);
        Assert.Equal(remaining.AreaAt(8, 16), remaining.AreaAt(24, 16));
        Assert.Contains(Enumerable.Range(0, map.Height), y => map.IsCliff(16, y));
        Assert.Contains(Enumerable.Range(0, map.Height), y => map[16, y].Biome == BiomeId.AncientRoad);
    }
}
