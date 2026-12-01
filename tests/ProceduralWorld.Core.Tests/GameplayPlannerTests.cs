using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class GameplayPlannerTests
{
    [Theory]
    [InlineData(1337)]
    [InlineData(42)]
    [InlineData(8128)]
    public void GeneratedWorldHasReachableCourtAndTwoWideApproaches(int seed)
    {
        var options = new WorldGenerationOptions { Seed = seed, Gameplay = new GameplayProfile() };
        var result = WorldGenerator.GenerateDetailed(options);
        var gameplay = Assert.IsType<GameplayWorld>(result.Gameplay);
        var terrain = result.Map;

        Assert.Equal(2, gameplay.Routes.Count);
        Assert.Equal(2, gameplay.Landmark.Entrances.Count);
        Assert.True(gameplay.Quality.MinimumRouteClearance >= gameplay.Profile.MinimumRouteWidth / 2f);
        Assert.True(gameplay.Quality.ArenaClearance >= gameplay.Profile.ArenaRadius + gameplay.Profile.PlayerRadius);
        Assert.True(gameplay.Quality.StarterDanger <= gameplay.Profile.MaximumStarterDanger);
        Assert.NotEqual(0, gameplay.Regions.RegionAt(gameplay.Landmark.Center.X, gameplay.Landmark.Center.Y));
        Assert.False(gameplay.CanSpawnAt(gameplay.Entry.X, gameplay.Entry.Y));
        Assert.Equal(BiomeId.RuinCourt, terrain[gameplay.Landmark.Center.X, gameplay.Landmark.Center.Y].Biome);
        Assert.Equal("gameplay sites and encounters", result.Timings[^1].Pass);
        Assert.Same(terrain, gameplay.Terrain);
        foreach (var route in gameplay.Routes)
        {
            Assert.Equal(gameplay.Entry, route.Tiles[0]);
            Assert.Equal(gameplay.Landmark.Center, route.Tiles[^1]);
            for (int index = 1; index < route.Tiles.Count; index++)
                Assert.True(gameplay.Traversal.CanStep(route.Tiles[index - 1], route.Tiles[index], gameplay.Profile.MinimumRouteWidth / 2f));
        }
    }

    [Fact]
    public void UnsatisfiableTerrainIsRejectedRatherThanPublishingAnInvalidLayout()
    {
        var terrain = TraversalTests.Terrain(32, 32, (_, _) => BiomeId.Ocean);

        var exception = Assert.Throws<GameplayGenerationException>(() => GameplayPlanner.Build(terrain, terrain.Tiles.ToArray(),
            TraversalTests.SmallProfile with { WorldExtent = 32f }, CancellationToken.None));

        Assert.Contains("entry", exception.Message);
    }

    [Theory]
    [InlineData(ContinentShape.Island, 15)]
    [InlineData(ContinentShape.Island, 24)]
    [InlineData(ContinentShape.Archipelago, 0)]
    [InlineData(ContinentShape.Archipelago, 2)]
    [InlineData(ContinentShape.Archipelago, 5)]
    public void JointPlacementHandlesPreviouslyBottleneckedWorlds(ContinentShape shape, int seed)
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
        {
            Shape = shape, Seed = seed, Gameplay = new GameplayProfile(),
        });
        var gameplay = Assert.IsType<GameplayWorld>(result.Gameplay);
        Assert.Equal(2, gameplay.Routes.Count);
        Assert.Equal(12, gameplay.Regions.Regions.Count);
        Assert.True(gameplay.Quality.StarterDanger <= gameplay.Profile.MaximumStarterDanger);
        Assert.True(gameplay.Quality.ArenaClearance >= gameplay.Profile.ArenaRadius + gameplay.Profile.PlayerRadius);
    }
}
