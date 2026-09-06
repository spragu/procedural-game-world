using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class CrossingPlannerTests
{
    [Fact]
    public void ConstructedBridgeJoinsBanksAtRouteWidth()
    {
        var original = TraversalTests.Terrain(64, 64, (column, _) => column is 31 or 32 ? BiomeId.River : BiomeId.Grassland);
        var tiles = original.Tiles.ToArray();
        var terrain = new WorldMap(original.Options, tiles);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 64f };
        var crossings = CrossingPlanner.Build(terrain, tiles, profile, CancellationToken.None);
        var traversal = TraversalPlanner.Build(terrain, profile);

        Assert.NotEmpty(crossings);
        foreach (var crossing in crossings)
        {
            Assert.True(crossing.Width >= profile.MinimumRouteWidth);
            Assert.Equal(BiomeId.RiverBridge, terrain[crossing.Center.X, crossing.Center.Y].Biome);
            Assert.NotNull(RoutePlanner.Find(traversal, crossing.From, crossing.To, profile.MinimumRouteWidth / 2f));
        }
        Assert.Single(ConnectivityMap.Build(traversal, profile.MinimumRouteWidth / 2f).Areas);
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