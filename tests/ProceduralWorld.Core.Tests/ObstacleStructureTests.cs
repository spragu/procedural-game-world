using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Tests;

public sealed class ObstacleStructureTests
{
    [Fact]
    public void LocalFloodRejectsASealedCourtyardAndAllowsAnOpening()
    {
        var terrain = TraversalTests.Terrain(32, 32, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { WorldExtent = 32f });
        var collision = new WorldTileCollision[terrain.TileCount];
        var footprint = new List<int>();
        for (int y = 8; y <= 14; y++)
            for (int x = 8; x <= 14; x++)
                if (x is 8 or 14 || y is 8 or 14) footprint.Add(terrain.Index(x, y));

        Assert.False(StructureConnectivity.PreservesLocalAccess(traversal, footprint, collision, CancellationToken.None));
        for (int x = 10; x <= 12; x++) footprint.Remove(terrain.Index(x, 8));
        Assert.True(StructureConnectivity.PreservesLocalAccess(traversal, footprint, collision, CancellationToken.None));
    }

    [Fact]
    public void AWorldWithCompoundObjectsPassesFinalObstacleValidation()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = 1337, Gameplay = new GameplayProfile() });
        var gameplay = Assert.IsType<GameplayWorld>(result.Gameplay);
        var templates = StructureCatalogue.BuiltIn;
        Assert.Equal(4, templates.Count);
        int structures = gameplay.Obstacles.Count(obstacle => templates.ContainsKey(obstacle.ArchetypeId));
        Assert.True(structures > 0);
        Assert.All(gameplay.Obstacles.Take(structures), obstacle =>
        {
            var template = templates[obstacle.ArchetypeId];
            var candidate = new ObstacleCandidate("fixture", 0, 0, 0, template.Archetype, obstacle.WorldX, obstacle.WorldY,
                obstacle.Scale, obstacle.Variant, obstacle.RotationDegrees, 0f) { Structure = template };
            var footprint = new List<int>();
            Assert.True(ObstacleFootprintRaster.Rasterize(candidate, result.Map, gameplay.Traversal.Scale, footprint));
            Assert.True(footprint.Count > 1);
            Assert.All(footprint, index => Assert.False(gameplay.Traversal.CanOccupy(index % result.Map.Width, index / result.Map.Width)));
        });
        Assert.Equal("gameplay obstacle validation", result.Timings[^1].Pass);
    }
}
