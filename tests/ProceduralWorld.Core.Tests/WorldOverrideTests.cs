using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldOverrideTests
{
    [Fact]
    public void AuthoredOperationsPreserveTheBaseAndRebuildCollisionAndReservations()
    {
        var original = FlatWorld();
        var added = WorldOverrideLayer.Parse("""
            {"version":1,
             "paintBiome":[{"bounds":{"x":30,"y":4,"width":2,"height":2},"biome":"savanna"}],
             "noBuild":[{"x":32,"y":16,"width":2,"height":2}],
             "placeObstacles":[{"archetype":"roadside-milestone","x":37,"y":18}],
             "pinSites":[{"name":"East Lookout","kind":"discovery","x":37,"y":7,"radius":2}]}
            """u8);
        var edited = WorldOverridePass.Apply(original, added, CancellationToken.None);
        Assert.Equal(BiomeId.Grassland, original.Map[30, 4].Biome);
        Assert.Equal(BiomeId.Savanna, edited.Map[30, 4].Biome);
        Assert.Equal(GameplayReservation.NoBuild, edited.Gameplay!.ReservationAt(32, 16));
        Assert.False(edited.Gameplay.Traversal.CanOccupy(37, 18));
        Assert.Equal("East Lookout", edited.Gameplay.SiteAt(37, 7)?.Name);
        Assert.Empty(original.Gameplay!.Obstacles);

        var removed = WorldOverrideLayer.Parse("""
            {"version":1,"removeObstacles":[{"archetype":"roadside-milestone","x":37,"y":18}]}
            """u8);
        var restored = WorldOverridePass.Apply(edited, removed, CancellationToken.None);
        Assert.Empty(restored.Gameplay!.Obstacles);
        Assert.True(restored.Gameplay.Traversal.CanOccupy(37, 18));
        Assert.NotEqual(0, restored.Gameplay.Regions.RegionAt(37, 18));
    }

    [Fact]
    public void PaintingAContinuousBarrierFailsTheObstacleReachabilityCheck()
    {
        var layer = WorldOverrideLayer.Parse("""
            {"version":1,
             "paintBiome":[{"bounds":{"x":23,"y":0,"width":2,"height":24},"biome":"deepOcean"}]}
            """u8);
        var failure = Assert.Throws<GameplayGenerationException>(
            () => WorldOverridePass.Apply(FlatWorld(), layer, CancellationToken.None));
        Assert.Contains("Obstacles cut off tile", failure.Message);
    }

    private static WorldGenerationResult FlatWorld()
    {
        var flat = TraversalTests.Terrain(48, 24, (_, _) => BiomeId.Grassland);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 48, RegionCount = 1 };
        var map = new WorldMap(flat.Options with { Gameplay = profile }, flat.Tiles.ToArray());
        var entry = new TilePosition(6, 8);
        var center = new TilePosition(12, 8);
        var traversal = TraversalPlanner.Build(map, profile);
        var regions = RegionPlanner.Build(traversal, entry);
        var route = RoutePlanner.Find(traversal, entry, center, radius: 1)!;
        var landmark = new WorldLandmark("Entrance court", center, 2, [center]);
        var quality = new GameplayQualityReport(regions.Connectivity.WalkableTiles, regions.Regions[0].TileCount,
            0, 1, 0, 1, 3, 0);
        var world = new GameplayWorld(regions, entry, landmark, [route], [], new GameplayReservation[map.TileCount], quality);
        return new WorldGenerationResult(map, [], TimeSpan.Zero, 1, world);
    }
}
