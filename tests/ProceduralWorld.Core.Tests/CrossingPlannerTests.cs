using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class CrossingPlannerTests
{
    [Fact]
    public void BroadBridgesSpanCurvedBanksWithoutFillingLakes()
    {
        var original = TraversalTests.Terrain(96, 96, (column, row) =>
            column >= 36 + row / 6 && column <= 37 + row / 6 ? BiomeId.River : BiomeId.Grassland);
        var tiles = original.Tiles.ToArray();
        var terrain = new WorldMap(original.Options, tiles);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 96f, MinimumRouteWidth = 4f, ArenaExitWidth = 6f };

        var crossings = CrossingPlanner.Build(terrain, tiles, profile, default);
        var traversal = TraversalPlanner.Build(terrain, profile);

        Assert.NotEmpty(crossings);
        Assert.All(crossings, crossing => Assert.NotNull(RoutePlanner.Find(traversal, crossing.From, crossing.To, 9f)));
        Assert.Single(ConnectivityMap.Build(traversal, 9f).Areas);
    }

    [Fact]
    public void CrossingDistanceUsesTheBridgeAndBankFootprint()
    {
        var crossing = new WorldCrossing(1, new(10, 20), new(30, 20), new(20, 20), 6f);

        Assert.Equal(0f, crossing.DistanceTo(new(10, 20), 1f));
        Assert.Equal(0f, crossing.DistanceTo(new(30, 22), 1f));
        Assert.Equal(2f, crossing.DistanceTo(new(20, 25), 1f));
        Assert.Equal(1.5f, crossing.DistanceTo(new(8, 20), 1f));
    }

    [Fact]
    public void ConstructedBridgeJoinsBanksAtPlanningWidth()
    {
        var original = TraversalTests.Terrain(64, 64, (column, _) => column is 31 or 32 ? BiomeId.River : BiomeId.Grassland);
        var tiles = original.Tiles.ToArray();
        var terrain = new WorldMap(original.Options, tiles);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 64f };
        var crossings = CrossingPlanner.Build(terrain, tiles, profile, CancellationToken.None);
        var traversal = TraversalPlanner.Build(terrain, profile);
        float planningRadius = 1.5f * Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth);

        Assert.NotEmpty(crossings);
        foreach (var crossing in crossings)
        {
            Assert.True(crossing.Width >= planningRadius * 2f);
            Assert.Equal(BiomeId.RiverBridge, terrain[crossing.Center.X, crossing.Center.Y].Biome);
            Assert.NotNull(RoutePlanner.Find(traversal, crossing.From, crossing.To, planningRadius));
        }
        Assert.Single(ConnectivityMap.Build(traversal, planningRadius).Areas);
    }

    [Theory]
    [InlineData(BiomeId.Lake)]
    [InlineData(BiomeId.Ocean)]
    public void DoesNotConstructAcrossLakesOrOcean(BiomeId water)
    {
        var original = TraversalTests.Terrain(32, 32, (column, _) => column == 16 ? water : BiomeId.Grassland);
        var tiles = original.Tiles.ToArray();
        var terrain = new WorldMap(original.Options, tiles);
        string before = WorldFingerprint.Compute(terrain);

        Assert.Empty(CrossingPlanner.Build(terrain, tiles, TraversalTests.SmallProfile with { WorldExtent = 32f }, CancellationToken.None));
        Assert.Equal(before, WorldFingerprint.Compute(terrain));
    }
}