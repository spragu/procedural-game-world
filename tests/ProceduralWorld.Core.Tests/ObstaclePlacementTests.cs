using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Tests;

public sealed class ObstaclePlacementTests
{
    [Fact]
    public void PlacesLargestFirstAndLeavesAGapFromEveryBlocker()
    {
        var terrain = TraversalTests.Terrain(64, 64, (x, y) => x == 8 ? BiomeId.Lake :
            (x, y) == (30, 34) ? BiomeId.Glacier : BiomeId.TemperateForest);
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
        var scatter = gameplay.Obstacles.Where(obstacle => ObstacleCatalogue.BuiltIn.ContainsKey(obstacle.ArchetypeId)).ToArray();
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
}
