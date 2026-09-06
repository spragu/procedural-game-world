using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class RegionPlannerTests
{
    [Fact]
    public void ConnectivityRespectsWaterBarriersAndDoesNotInventIslandLinks()
    {
        var map = TraversalTests.Terrain(16, 16, (column, _) => column == 8 ? BiomeId.River : BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(map, TraversalTests.SmallProfile);
        var connectivity = ConnectivityMap.Build(traversal, traversal.Profile.PlayerRadius);

        Assert.Equal(2, connectivity.Areas.Count);
        Assert.Equal(240, connectivity.WalkableTiles);
        Assert.NotEqual(connectivity.AreaAt(7, 8), connectivity.AreaAt(9, 8));
        Assert.Equal(0, connectivity.AreaAt(8, 8));
        Assert.Equal(0, connectivity.AreaAt(-1, 8));
    }

    [Fact]
    public void RegionGrowthCoversOnlyTheEntryComponentAndRemainsConnected()
    {
        var map = TraversalTests.Terrain(32, 32, (column, row) =>
            column == 16 || (column == 8 && row < 24) ? BiomeId.River : BiomeId.Grassland);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 32f, RegionCount = 5 };
        var traversal = TraversalPlanner.Build(map, profile);
        var regions = RegionPlanner.Build(traversal, new(4, 4));

        Assert.Equal(5, regions.Regions.Count);
        Assert.Equal(0, regions.RegionAt(20, 4));
        foreach (WorldRegion region in regions.Regions)
        {
            var reached = new HashSet<TilePosition> { region.Anchor };
            var frontier = new Queue<TilePosition>();
            frontier.Enqueue(region.Anchor);
            while (frontier.TryDequeue(out var current))
            {
                TilePosition[] neighbors = [new(current.X - 1, current.Y), new(current.X + 1, current.Y),
                    new(current.X, current.Y - 1), new(current.X, current.Y + 1)];
                foreach (var next in neighbors)
                    if (regions.RegionAt(next.X, next.Y) == region.Id && reached.Add(next)) frontier.Enqueue(next);
            }
            Assert.Equal(region.TileCount, reached.Count);
            foreach (ushort neighbor in region.Neighbors)
                Assert.Contains(region.Id, regions.Regions[neighbor - 1].Neighbors);
        }
        Assert.Equal(regions.Connectivity.Areas.Single(area => area.Id == regions.PlayableAreaId).TileCount,
            regions.Regions.Sum(region => region.TileCount));
    }

    [Fact]
    public void IdenticalTerrainProducesIdenticalRegionIdentitiesAndBoundaries()
    {
        var terrain = TraversalTests.Terrain(32, 32, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { WorldExtent = 32f });
        var first = RegionPlanner.Build(traversal, new(4, 4));
        var second = RegionPlanner.Build(traversal, new(4, 4));

        Assert.Equal(first.Labels.ToArray(), second.Labels.ToArray());
        Assert.Equal(first.Regions.Select(region => region.Name), second.Regions.Select(region => region.Name));
        Assert.Equal(first.Regions.Select(region => region.AverageDanger), second.Regions.Select(region => region.AverageDanger));
    }
}