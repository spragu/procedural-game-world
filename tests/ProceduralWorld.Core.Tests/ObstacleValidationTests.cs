using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Tests;

public sealed class ObstacleValidationTests
{
    [Fact]
    public void RegeneratesTheExpandedSolidCatalogueAcrossItsBiomeGroups()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
        {
            Seed = 1337,
            Size = new WorldSize(1024, 640, 2f),
            Gameplay = new GameplayProfile(),
        });
        var assertions = new Dictionary<BiomeId, string[]>
        {
            [BiomeId.Grassland] = ["thorn-acacia", "termite-mound"],
            [BiomeId.Savanna] = ["thorn-acacia", "termite-mound"],
            [BiomeId.Shrubland] = ["thorn-acacia", "termite-mound"],
            [BiomeId.Marsh] = ["marsh-deadwood"],
            [BiomeId.Stream] = ["stream-standing-stone"],
            [BiomeId.ShallowWater] = ["stream-standing-stone"],
            [BiomeId.Desert] = ["sandstone-hoodoo", "badland-spire"],
            [BiomeId.Badlands] = ["sandstone-hoodoo", "badland-spire"],
            [BiomeId.Tundra] = ["scree-boulder", "alpine-dead-pine"],
            [BiomeId.AlpineMeadow] = ["scree-boulder", "alpine-dead-pine"],
            [BiomeId.RockyMountain] = ["scree-boulder", "alpine-dead-pine"],
            [BiomeId.SnowPeak] = ["ice-shard", "ice-serac"],
            [BiomeId.Glacier] = ["ice-shard", "ice-serac"],
            [BiomeId.AshWaste] = ["basalt-column", "charred-trunk"],
            [BiomeId.Volcanic] = ["basalt-column", "charred-trunk"],
            [BiomeId.Blightlands] = ["blight-growth"],
        };
        var map = world.Map;
        var placed = world.Gameplay!.Obstacles.ToLookup(obstacle => map[
            (int)(obstacle.WorldX / map.Scale.TileSize), (int)(obstacle.WorldY / map.Scale.TileSize)].Biome);
        foreach (var (biome, archetypes) in assertions)
        {
            Assert.Contains(placed[biome], obstacle => archetypes.Contains(obstacle.ArchetypeId, StringComparer.Ordinal) &&
                obstacle.Collision.HasFlag(WorldTileCollision.BlocksWalking));
        }
        Assert.Contains(world.GenerationPasses!, pass => pass.Name == "gameplay obstacle validation");
    }

    [Theory]
    [InlineData(0.35f)]
    [InlineData(1f)]
    public void RejectsAnOccupableTileCutOffFromTheEntry(float radius)
    {
        var terrain = TraversalTests.Terrain(32, 16, (_, _) => BiomeId.Grassland);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 32f };
        var entry = new TilePosition(4, 8);
        var before = TraversalPlanner.Build(terrain, profile);
        var beforeAreas = ConnectivityMap.Build(before, radius);
        var blockers = new WorldTileCollision[terrain.TileCount];
        for (int y = 0; y < terrain.Height; y++) blockers[terrain.Index(16, y)] = WorldTileCollision.BlocksWalking;

        var cutOff = TraversalPlanner.BuildWithObstacles(terrain, profile, blockers, CancellationToken.None);
        var cutOffAreas = ConnectivityMap.Build(cutOff, radius);
        Assert.True(cutOff.CanOccupy(24, 8, radius));
        var failure = Assert.Throws<GameplayGenerationException>(() => ObstacleValidation.ValidateReachability(
            beforeAreas, cutOffAreas, cutOff, entry, radius, CancellationToken.None));
        Assert.Contains("cut off tile", failure.Message);

        for (int y = 5; y <= 11; y++) blockers[terrain.Index(16, y)] = WorldTileCollision.None;
        var open = TraversalPlanner.BuildWithObstacles(terrain, profile, blockers, CancellationToken.None);
        ObstacleValidation.ValidateReachability(beforeAreas, ConnectivityMap.Build(open, radius), open, entry, radius, CancellationToken.None);
    }
}
