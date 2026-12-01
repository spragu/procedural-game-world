using System.Text.Json;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class EncounterPlannerTests
{
    [Theory]
    [InlineData(1337)]
    [InlineData(42)]
    [InlineData(14)]
    public void EncounterMetadataRespectsFootprintsRegionsAndProtectedApproaches(int seed)
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = seed, Gameplay = new GameplayProfile() }).Gameplay!;
        Assert.NotEmpty(world.Encounters);
        Assert.Contains(world.Encounters, encounter => encounter.Stage == ProgressionStage.Endgame);
        Assert.Contains(world.Encounters, encounter => encounter.SiteId.HasValue);
        Assert.Equal(world.Encounters.Count, world.Encounters.Select(encounter => encounter.Id).Distinct().Count());
        foreach (var encounter in world.Encounters)
        {
            Assert.Equal(EncounterCatalog.FamilyFor(world.Regions.Regions[encounter.RegionId - 1].Theme), encounter.Family);
            Assert.Equal(EncounterCatalog.PatternFor(encounter.Family), encounter.Pattern);
            Assert.True(encounter.ThreatBudget > 0);
            Assert.True(encounter.LeashRadius <= encounter.ClearRadius);
            Assert.NotEmpty(encounter.SpawnPoints);
            Assert.Same(encounter, world.EncounterAt(encounter.Center.X, encounter.Center.Y));
            foreach (var position in encounter.SpawnPoints)
            {
                Assert.True(SitePlacement.CanSpawn(world.Regions, world.Reservations, position, encounter.ActorRadius));
                Assert.True(world.CanSpawnAt(position.X, position.Y));
                float distance = MathF.Sqrt(CrossingPlanner.SquaredDistance(position, encounter.Center)) * world.Traversal.Scale.TileSize;
                Assert.True(distance + encounter.ActorRadius <= encounter.ClearRadius);
                foreach (var other in encounter.SpawnPoints.Where(other => other != position))
                    Assert.True(MathF.Sqrt(CrossingPlanner.SquaredDistance(position, other)) * world.Traversal.Scale.TileSize >= encounter.ActorRadius * 2f);
            }
        }
        foreach (var site in world.Sites.Where(site => site.Kind != WorldSiteKind.PublicEvent))
            Assert.DoesNotContain(world.Encounters, encounter => encounter.SiteId == site.Id);
        Assert.Equal(world.Encounters.Count, world.Quality.EncounterLocations);
        Assert.Equal(world.Encounters.Sum(encounter => encounter.SpawnPoints.Count), world.Quality.SpawnPoints);
    }

    [Fact]
    public void ZeroDifficultyDoesNotCreateHostileSitesOrEncounterBudgets()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { DifficultyStrength = 0f, Gameplay = new GameplayProfile() }).Gameplay!;
        Assert.Empty(world.Encounters);
        Assert.All(world.Sites, site => Assert.Equal(WorldSiteKind.Discovery, site.Kind));
    }

    [Fact]
    public void DisablingOptionalSitesKeepsProgressionEncounterLocations()
    {
        var enabled = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() }).Gameplay!;
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile { SitesPerRegion = 0 } }).Gameplay!;
        Assert.Empty(world.Sites);
        Assert.NotEmpty(world.Encounters);
        Assert.Equal(JsonSerializer.Serialize(enabled.Encounters.Where(encounter => encounter.Stage.HasValue)),
            JsonSerializer.Serialize(world.Encounters));
        Assert.All(world.Encounters, encounter => Assert.True(encounter.Stage.HasValue));
    }

    [MultiCoreFact]
    public void OptionalSitesAndEncountersReproduceAcrossWorkerCounts()
    {
        var options = new WorldGenerationOptions { Gameplay = new GameplayProfile() };
        var serial = WorldGenerator.GenerateDetailed(options, new WorldGenerationExecutionOptions { MaxDegreeOfParallelism = 1 }).Gameplay!;
        var parallel = WorldGenerator.GenerateDetailed(options, new WorldGenerationExecutionOptions { MaxDegreeOfParallelism = 2 }).Gameplay!;

        Assert.Equal(JsonSerializer.Serialize(serial.Sites), JsonSerializer.Serialize(parallel.Sites));
        Assert.Equal(JsonSerializer.Serialize(serial.Encounters), JsonSerializer.Serialize(parallel.Encounters));
        Assert.Equal(serial.Reservations.ToArray(), parallel.Reservations.ToArray());
    }

    [Fact]
    public void SpawnFootprintCannotOverlapProtectedTileEvenWhenItsCenterIsClear()
    {
        var terrain = TraversalTests.Terrain(16, 16, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { RegionCount = 1 });
        var regions = RegionPlanner.Build(traversal, new(2, 8));
        var reservations = new GameplayReservation[256];
        reservations[8 * 16 + 9] = GameplayReservation.NoSpawn;

        Assert.False(SitePlacement.CanSpawn(regions, reservations, new(8, 8), 0.5f));
        Assert.True(SitePlacement.CanSpawn(regions, reservations, new(7, 8), 0.5f));
        reservations[8 * 16 + 9] = GameplayReservation.Arena;
        Assert.True(SitePlacement.CanSpawn(regions, reservations, new(8, 8), 0.5f));
    }
}