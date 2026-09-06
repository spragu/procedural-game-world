using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using Xunit.Abstractions;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldProgressionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1337)]
    [InlineData(42)]
    public void LargestWorldsKeepTheSameInwardProgressionGuarantees(int seed) =>
        MainRoadReachesTheDangerousInteriorRatherThanANearbySideCourt(seed, 4096, 4096, ContinentShape.Continent);

    [Theory]
    [InlineData(1337, 512, 320, ContinentShape.Continent)]
    [InlineData(42, 512, 320, ContinentShape.Continent)]
    [InlineData(8128, 512, 320, ContinentShape.Continent)]
    [InlineData(1337, 1024, 1024, ContinentShape.Continent)]
    [InlineData(42, 1024, 1024, ContinentShape.Continent)]
    [InlineData(14, 512, 320, ContinentShape.Archipelago)]
    [InlineData(14, 1024, 640, ContinentShape.Archipelago)]
    [InlineData(1337, 512, 320, ContinentShape.Island)]
    [InlineData(1337, 1024, 640, ContinentShape.Island)]
    public void MainRoadReachesTheDangerousInteriorRatherThanANearbySideCourt(int seed, int width, int height, ContinentShape shape)
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
        {
            Seed = seed, Width = width, Height = height, Shape = shape, Gameplay = new GameplayProfile(),
        });
        var world = result.Gameplay!;
        var target = world.Landmark.Center;
        float entryDistance = CoreDistance(world.Entry);
        float targetDistance = CoreDistance(target);
        float danger = result.Map[target.X, target.Y].Danger;
        float highestDanger = 0f;
        TilePosition highestPosition = default;
        foreach (int index in CandidateGrid.Indices(width, height, 8192, CancellationToken.None))
        {
            int column = index % width;
            int row = index / width;
            if (world.Regions.RegionAt(column, row) == 0 ||
                world.Traversal.ClearanceAt(column, row) < world.Profile.ArenaRadius + world.Profile.PlayerRadius) continue;
            if (result.Map[column, row].Danger > highestDanger)
            {
                highestDanger = result.Map[column, row].Danger;
                highestPosition = new(column, row);
            }
        }

        output.WriteLine($"{seed} {width}x{height}: core distance {entryDistance:F1} -> {targetDistance:F1}, danger {danger:F3}/{highestDanger:F3}");
        if (danger < highestDanger - 0.12f)
        {
            float planningRadius = 1.5f * Math.Max(world.Profile.MinimumRouteWidth, world.Profile.ArenaExitWidth);
            var travelAreas = ConnectivityMap.Build(world.Traversal, planningRadius);
            output.WriteLine($"Highest-danger court {highestPosition}, core distance {CoreDistance(highestPosition):F1}, " +
                $"travel area {travelAreas.AreaAt(highestPosition.X, highestPosition.Y)}; entry {world.Entry}, " +
                $"travel area {travelAreas.AreaAt(world.Entry.X, world.Entry.Y)}; {world.Crossings.Count} crossings; {world.Quality.PlacementAttempts} attempts.");
        }
        Assert.True(targetDistance < entryDistance * 0.65f, "The destination must progress substantially inland from the landing.");
        Assert.True(targetDistance < world.Profile.WorldExtent * 0.25f, "The main road must reach the interior quarter-radius of the world.");
        Assert.True(danger >= highestDanger - 0.12f, "The destination must reach high-danger land, not moderate outskirts.");
        Assert.All(world.Routes, route => Assert.Equal(target, route.Tiles[^1]));
        Assert.Equal(3, world.Quality.ProgressionLandmarks);
        Assert.Equal(danger, world.Quality.EndgameDanger);
        Assert.Equal(targetDistance, world.Quality.EndgameDistanceToCenter);
        Assert.Equal(world.Routes[0].Length, world.Quality.MainRouteLength);

        float CoreDistance(TilePosition position)
        {
            float deltaX = (position.X + 0.5f - width * 0.5f) * world.Traversal.Scale.TileSize;
            float deltaY = (position.Y + 0.5f - height * 0.5f) * world.Traversal.Scale.TileSize;
            return MathF.Sqrt(deltaX * deltaX + deltaY * deltaY);
        }
    }

    [Fact]
    public void ImpassableMapCenterUsesNearbyDangerousLandWithoutFillingTheWater()
    {
        const int width = 128;
        var tiles = new WorldTile[width * width];
        var profile = TraversalTests.SmallProfile with { WorldExtent = 128f, ArenaRadius = 6f, ArenaExitWidth = 4f, MinimumLandmarkDistance = 24f };
        for (int row = 0; row < width; row++)
            for (int column = 0; column < width; column++)
            {
                float coreDistance = MathF.Sqrt((column - 64) * (column - 64) + (row - 64) * (row - 64));
                bool water = coreDistance < 8f || column < 3 || row < 3 || column >= width - 3 || row >= width - 3;
                tiles[row * width + column] = new WorldTile(water ? BiomeId.Lake : BiomeId.Grassland,
                    water ? 0.3f : 0.6f, 0.5f, 0.5f, Math.Min(Math.Min(column, row), Math.Min(width - 1 - column, width - 1 - row)),
                    0f, 0f, Math.Clamp(1f - coreDistance / 70f, 0f, 1f));
            }
        var map = new WorldMap(new WorldGenerationOptions { Width = width, Height = width, Gameplay = profile }, tiles);
        var world = GameplayPlanner.Build(map, tiles, profile, CancellationToken.None);

        Assert.Equal(BiomeId.Lake, map[64, 64].Biome);
        Assert.NotEqual(new TilePosition(64, 64), world.Landmark.Center);
        Assert.InRange(world.Quality.EndgameDistanceToCenter, 8f, 32f);
        Assert.True(world.Quality.EndgameDanger > world.Quality.StarterDanger);
        Assert.All(world.Routes, route => Assert.Equal(world.Landmark.Center, route.Tiles[^1]));
    }
}