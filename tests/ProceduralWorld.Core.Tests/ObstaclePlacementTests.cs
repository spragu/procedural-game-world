using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Tests;

public sealed class ObstaclePlacementTests
{
    [Fact]
    public void SignatureHazardsLeaveTheSolidFootprintEmpty()
    {
        var terrain = TraversalTests.Terrain(64, 64, (_, _) => BiomeId.CrystalFields);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 64, ExtraObstacles = WorldObstacleLayers.SignatureBiomes };
        var regions = RegionPlanner.Build(TraversalPlanner.Build(terrain, profile), new(10, 16));
        var solid = ObstacleCatalogue.Signature["crystal-spire"];
        var hazard = ObstacleCatalogue.Signature["static-vent"];
        ObstacleCandidate[] placements =
        [
            new("crystal-fault", 1, 24, 24, hazard, 24.5f, 24.5f, 1, 0, 0, 1),
            new("crystal-fault", 0, 24, 24, solid, 24.5f, 24.5f, 1, 0, 0, 1),
            new("crystal-fault", 1, 42, 42, hazard, 42.5f, 42.5f, 1, 0, 0, 1),
        ];
        var result = ObstaclePlacement.Place(regions, new GameplayReservation[terrain.TileCount],
            placements, [], CancellationToken.None);
        Assert.Equal(new[] { solid.Id, hazard.Id }, result.Obstacles.Select(obstacle => obstacle.ArchetypeId));
        Assert.Equal(WorldTileCollision.None, result.Collision[terrain.Index(42, 42)]);
    }

    [Fact]
    public void PlacesLargestFirstAndLeavesAGapFromEveryBlocker()
    {
        var terrain = TraversalTests.Terrain(64, 64, (x, y) => x == 8 ? BiomeId.Lake :
            (x, y) == (30, 34) ? BiomeId.Stream : BiomeId.TemperateForest);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 64f };
        var traversal = TraversalPlanner.Build(terrain, profile);
        var regions = RegionPlanner.Build(traversal, new(20, 16));
        var reservations = new GameplayReservation[terrain.TileCount];
        reservations[terrain.Index(45, 18)] = GameplayReservation.PrimaryRoute;
        var large = Candidate("mossy-boulder", 24.5f, 16.5f);
        var far = Candidate("oak", 43.5f, 42.5f);
        ObstacleCandidate[] candidates =
        [
            Candidate("oak", 27.5f, 16.5f), Candidate("oak", 11.5f, 42.5f), Candidate("oak", 31.5f, 34.5f),
            Candidate("oak", 3.5f, 42.5f), Candidate("oak", 43.5f, 18.5f), far, large,
        ];

        var result = ObstaclePlacement.Place(regions, reservations, candidates, [], CancellationToken.None);
        var reversed = ObstaclePlacement.Place(regions, reservations, candidates.Reverse().ToArray(), [], CancellationToken.None);
        Assert.Equal(result.Collision, reversed.Collision);
        Assert.Equal(result.Obstacles, reversed.Obstacles);
        Assert.Collection(result.Obstacles, obstacle => Assert.Equal(large.WorldX, obstacle.WorldX),
            obstacle => Assert.Equal(far.WorldX, obstacle.WorldX));

        var blocked = Enumerable.Range(0, terrain.TileCount).Where(index => result.Collision[index] != WorldTileCollision.None)
            .Select(index => (X: index % terrain.Width, Y: index / terrain.Width)).ToArray();
        float gap = ObstaclePlacement.MinimumGap(traversal);
        var updatedTraversal = TraversalPlanner.BuildWithObstacles(terrain, profile, result.Collision, CancellationToken.None);
        foreach (var (x, y) in blocked)
        {
            Assert.False(updatedTraversal.CanOccupy(x, y));
            Assert.True(Math.Min(Math.Min(x, terrain.Width - 1 - x), Math.Min(y, terrain.Height - 1 - y)) >= gap);
            Assert.True(SquareGap(x - 8, 0) >= gap);
            Assert.True(SquareGap(x - 30, y - 34) >= gap);
            Assert.True(SquareGap(x - 45, y - 18) >= ObstacleKeepOutField.Margin);
        }
        foreach (var left in blocked.Where(tile => tile.X < 30))
            foreach (var right in blocked.Where(tile => tile.X > 30))
                Assert.True(SquareGap(left.X - right.X, left.Y - right.Y) >= gap);

        static ObstacleCandidate Candidate(string id, float x, float y) =>
            new("forest-test", 0, (int)x, (int)y, ObstacleCatalogue.BuiltIn[id], x, y, 1f, 0, 0f, 1f);

        static int SquareGap(int dx, int dy) => Math.Max(Math.Max(0, Math.Abs(dx) - 1), Math.Max(0, Math.Abs(dy) - 1));
    }

    [Fact]
    public void GenerationPublishesForestObstaclesInFinalTraversal()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = 1337, Gameplay = new GameplayProfile() });
        var gameplay = Assert.IsType<GameplayWorld>(result.Gameplay);
        var scatter = gameplay.Obstacles.Where(obstacle => obstacle.ArchetypeId is "oak" or "birch" or "mossy-boulder").ToArray();
        Assert.NotEmpty(scatter);
        Assert.All(scatter, obstacle =>
        {
            int x = (int)(obstacle.WorldX / gameplay.Traversal.Scale.TileSize);
            int y = (int)(obstacle.WorldY / gameplay.Traversal.Scale.TileSize);
            Assert.True(gameplay.CollisionAt(x, y).HasFlag(WorldTileCollision.BlocksWalking));
            Assert.False(gameplay.Traversal.CanOccupy(x, y));
            Assert.False(gameplay.CanSpawnAt(x, y));
            Assert.True(result.Map[x, y].Biome is BiomeId.TemperateForest or BiomeId.BorealForest);
        });
    }

    [Fact]
    public void FirstCataloguePlacesForestShoreAndRoadsidePropsOnOneValidatedWorld()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = 1337, Gameplay = new GameplayProfile() });
        var gameplay = Assert.IsType<GameplayWorld>(result.Gameplay);
        Assert.Contains(gameplay.Obstacles, value => value.ArchetypeId == "mossy-boulder");
        var driftwood = gameplay.Obstacles.Where(value => value.ArchetypeId == "driftwood-rocks").ToArray();
        Assert.NotEmpty(driftwood);
        Assert.All(driftwood, value =>
        {
            var position = TileAt(value);
            Assert.True(result.Map[position.X, position.Y].Biome is BiomeId.Beach or BiomeId.RockyShore or BiomeId.SaltMarsh or BiomeId.Marsh);
        });
        var roadside = gameplay.Obstacles.Where(value => value.ArchetypeId is "roadside-milestone" or "ruined-archway" or "meridian-monolith").ToArray();
        Assert.NotEmpty(roadside);
        foreach (var obstacle in roadside)
        {
            var position = TileAt(obstacle);
            const GameplayReservation roads = GameplayReservation.PrimaryRoute | GameplayReservation.AlternateRoute | GameplayReservation.NetworkRoad;
            Assert.Equal(GameplayReservation.None, gameplay.ReservationAt(position.X, position.Y) & roads);
            Assert.Contains(Enumerable.Range(position.Y - 10, 21), y => Enumerable.Range(position.X - 10, 21)
                .Any(x => (gameplay.ReservationAt(x, y) & roads) != GameplayReservation.None));
        }
        Assert.Equal("gameplay obstacle validation", result.Timings[^1].Pass);

        TilePosition TileAt(WorldObstacle value) => new((int)(value.WorldX / gameplay.Traversal.Scale.TileSize),
            (int)(value.WorldY / gameplay.Traversal.Scale.TileSize));
    }
}
