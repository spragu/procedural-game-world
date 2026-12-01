using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Tests;

public sealed class ObstacleFairnessTests
{
    [Fact]
    public void RejectsCornersThatWouldLookLikeAnOpenPassage()
    {
        var regions = FlatStarterRegion();
        var fairness = new ObstacleFairness(regions, [], CancellationToken.None);
        var map = regions.Traversal.Terrain;
        int first = map.Index(8, 8);
        int diagonal = map.Index(9, 9);
        int side = map.Index(9, 8);

        Assert.False(fairness.TryReserve([first, diagonal], WorldTileCollision.BlocksWalking));
        Assert.True(fairness.TryReserve([first, side, diagonal], WorldTileCollision.BlocksWalking));
    }

    [Fact]
    public void SightBlockersKeepTheirDistanceFromLandingsAndEntrances()
    {
        var regions = FlatStarterRegion();
        var map = regions.Traversal.Terrain;
        var fairness = new ObstacleFairness(regions, [new(5, 8), new(35, 8)], CancellationToken.None);

        Assert.False(fairness.TryReserve([map.Index(16, 8)], WorldTileCollision.BlocksSight));
        Assert.False(fairness.TryReserve([map.Index(24, 8)], WorldTileCollision.BlocksSight));
        Assert.True(fairness.TryReserve([map.Index(16, 8)], WorldTileCollision.BlocksWalking));
        Assert.True(fairness.TryReserve([map.Index(20, 8)], WorldTileCollision.BlocksSight));
    }

    [Fact]
    public void CapsStarterCoverageAndRejectsOverBudgetFootprintsAtomically()
    {
        var regions = FlatStarterRegion();
        var map = regions.Traversal.Terrain;
        var fairness = new ObstacleFairness(regions, [], CancellationToken.None);

        Assert.False(fairness.TryReserve([map.Index(6, 8), map.Index(7, 8), map.Index(8, 8), map.Index(9, 8), map.Index(10, 8)],
            WorldTileCollision.BlocksWalking));
        int accepted = 0;
        for (int x = 6; x < 16; x++)
            if (fairness.TryReserve([map.Index(x, 8)], WorldTileCollision.BlocksWalking)) accepted++;
        Assert.Equal(4, accepted);
    }

    private static RegionMap FlatStarterRegion()
    {
        var options = new WorldGenerationOptions { Width = 40, Height = 20 };
        var tiles = new WorldTile[options.Width * options.Height];
        Array.Fill(tiles, new WorldTile(BiomeId.Grassland, 0.5f, 0.5f, 0.5f, 0f, 0f, 0f, 0f));
        var map = new WorldMap(options, tiles);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 40f, RegionCount = 1 };
        return RegionPlanner.Build(TraversalPlanner.Build(map, profile), new(6, 8));
    }
}
