using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class CrossingRepairTests
{
    [Fact]
    public void RepairConnectsTheBlockedAlternateSidesAtRequiredWidth()
    {
        var (terrain, tiles, traversal, excluded, crossings) = Fixture();
        var start = new TilePosition(10, 32);
        var destination = new TilePosition(50, 32);
        Assert.Null(RoutePlanner.Find(traversal, start, destination, 1f, excluded));

        var route = CrossingPlanner.TryRepair(traversal, tiles, start, destination, excluded, crossings,
            (candidate, crossing) => true, CancellationToken.None);

        Assert.NotNull(route);
        Assert.Single(crossings, crossing => crossing.IsRouteRepair);
        Assert.DoesNotContain(route.Tiles, position => excluded.Contains(terrain.Index(position.X, position.Y)));
        var repaired = TraversalPlanner.Build(terrain, traversal.Profile);
        for (int index = 1; index < route.Tiles.Count; index++)
            Assert.True(repaired.CanStep(route.Tiles[index - 1], route.Tiles[index], 1f));
    }

    [Fact]
    public void RejectedBridgeTrialsRestoreTerrainAndFeatureMetadata()
    {
        var (terrain, tiles, traversal, excluded, crossings) = Fixture();
        string before = WorldFingerprint.Compute(terrain);
        int beforeCrossings = crossings.Count;
        int trials = 0;

        var route = CrossingPlanner.TryRepair(traversal, tiles, new(10, 32), new(50, 32), excluded, crossings,
            (candidate, crossing) =>
            {
                trials++;
                Assert.True(crossing.IsRouteRepair);
                Assert.DoesNotContain(crossing, crossings);
                Assert.Equal(BiomeId.RiverBridge, terrain[crossing.Center.X, crossing.Center.Y].Biome);
                return false;
            }, CancellationToken.None);

        Assert.Null(route);
        Assert.InRange(trials, 1, 3);
        Assert.Equal(before, WorldFingerprint.Compute(terrain));
        Assert.Equal(beforeCrossings, crossings.Count);
    }

    [Fact]
    public void CancellationAfterTrialConstructionRestoresTerrain()
    {
        var (terrain, tiles, traversal, excluded, crossings) = Fixture();
        string before = WorldFingerprint.Compute(terrain);
        using var cancellation = new CancellationTokenSource();

        Assert.Throws<OperationCanceledException>(() => CrossingPlanner.TryRepair(traversal, tiles, new(10, 32), new(50, 32),
            excluded, crossings, (candidate, crossing) => { cancellation.Cancel(); return true; }, cancellation.Token));

        Assert.Equal(before, WorldFingerprint.Compute(terrain));
        Assert.DoesNotContain(crossings, crossing => crossing.IsRouteRepair);
    }

    private static (WorldMap Terrain, WorldTile[] Tiles, TraversalMap Traversal, HashSet<int> Excluded, List<WorldCrossing> Crossings) Fixture()
    {
        var original = TraversalTests.Terrain(64, 64, (column, _) => column is 31 or 32 ? BiomeId.River : BiomeId.Grassland);
        var tiles = original.Tiles.ToArray();
        var terrain = new WorldMap(original.Options, tiles);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 64f };
        var crossings = CrossingPlanner.Build(terrain, tiles, profile, CancellationToken.None);
        var traversal = TraversalPlanner.Build(terrain, profile);
        var excluded = Enumerable.Range(0, 64 * 9).ToHashSet();
        return (terrain, tiles, traversal, excluded, crossings);
    }
}