using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class ArchipelagoRepairTests
{
    [Theory]
    [InlineData(14)]
    [InlineData(44)]
    [InlineData(53)]
    [InlineData(62)]
    [InlineData(67)]
    [InlineData(73)]
    [InlineData(74)]
    [InlineData(98)]
    public void RepairsPreviouslyRejectedApproaches(int seed)
    {
        var result = WorldGenerator.GenerateDetailed(
            new WorldGenerationOptions { Seed = seed, Shape = ContinentShape.Archipelago, Gameplay = new GameplayProfile() });
        var gameplay = Assert.IsType<GameplayWorld>(result.Gameplay);
        Assert.Equal(2, gameplay.Routes.Count);
        Assert.True(gameplay.Quality.ArenaClearance >= gameplay.Profile.ArenaRadius + gameplay.Profile.PlayerRadius);
        Assert.InRange(gameplay.Quality.PlacementAttempts, 1, 18);
        Assert.Equal(gameplay.Crossings.Count(crossing => crossing.IsRouteRepair), gameplay.Quality.RouteRepairCrossings);
        var entrances = gameplay.Landmark.Entrances;
        float separation = MathF.Sqrt(CrossingPlanner.SquaredDistance(entrances[0], entrances[1])) * gameplay.Traversal.Scale.TileSize;
        Assert.True(separation >= gameplay.Profile.ArenaExitWidth);
        Assert.False(gameplay.CanSpawnAt(gameplay.Entry.X, gameplay.Entry.Y));
        foreach (var route in gameplay.Routes)
            for (int index = 1; index < route.Tiles.Count; index++)
                Assert.True(gameplay.Traversal.CanStep(route.Tiles[index - 1], route.Tiles[index], gameplay.Profile.ArenaExitWidth / 2f));
        Assert.True(gameplay.Quality.MinimumRouteClearance >= gameplay.Profile.ArenaExitWidth / 2f);
    }
}