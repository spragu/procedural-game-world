using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class ProgressionPlannerTests
{
    [Theory]
    [InlineData(1337, ContinentShape.Continent)]
    [InlineData(42, ContinentShape.Continent)]
    [InlineData(8128, ContinentShape.Continent)]
    [InlineData(15, ContinentShape.Archipelago)]
    [InlineData(21, ContinentShape.Archipelago)]
    [InlineData(25, ContinentShape.Archipelago)]
    [InlineData(26, ContinentShape.Archipelago)]
    [InlineData(32, ContinentShape.Archipelago)]
    [InlineData(40, ContinentShape.Archipelago)]
    [InlineData(41, ContinentShape.Archipelago)]
    [InlineData(60, ContinentShape.Archipelago)]
    [InlineData(62, ContinentShape.Archipelago)]
    [InlineData(64, ContinentShape.Archipelago)]
    [InlineData(79, ContinentShape.Archipelago)]
    [InlineData(82, ContinentShape.Archipelago)]
    [InlineData(99, ContinentShape.Archipelago)]
    public void MilestonesFollowTheActualRoadWithClearSpaceAndIncreasingDanger(int seed, ContinentShape shape)
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = seed, Shape = shape, Gameplay = new GameplayProfile() });
        var world = result.Gameplay!;
        var planned = world.Landmarks;

        Assert.Equal(new[] { ProgressionStage.Frontier, ProgressionStage.Heartland, ProgressionStage.Endgame }, planned.Select(landmark => landmark.Stage));
        Assert.Equal(3, planned.Select(landmark => landmark.Pattern).Distinct().Count());
        Assert.Equal(world.Landmark.Center, planned[^1].Center);
        Assert.Equal("Meridian Heart", planned[^1].Name);
        for (int index = 0; index < planned.Count; index++)
        {
            var landmark = planned[index];
            Assert.Contains(landmark.Center, world.Routes[0].Tiles);
            Assert.True(world.Traversal.CanOccupy(landmark.Center.X, landmark.Center.Y, landmark.Radius + world.Profile.PlayerRadius));
            Assert.Equal(2, landmark.Entrances.Count);
            Assert.Same(landmark, world.LandmarkAt(landmark.Center.X, landmark.Center.Y));
            Assert.Equal(BiomeId.RuinCourt, result.Map[landmark.Center.X, landmark.Center.Y].Biome);
            Assert.InRange(Math.Abs(result.Map[landmark.Center.X, landmark.Center.Y].Danger - landmark.TargetDanger), 0f, 1f / 255f);
            Assert.True(world.CanSpawnAt(landmark.Center.X, landmark.Center.Y),
                $"{landmark.Stage} at {landmark.Center}, radius {landmark.Radius}, reservations {world.ReservationAt(landmark.Center.X, landmark.Center.Y)}, " +
                $"entrance distances {string.Join(',', landmark.Entrances.Select(entrance => MathF.Sqrt(CrossingPlanner.SquaredDistance(entrance, landmark.Center)) * world.Traversal.Scale.TileSize))}, " +
                $"nearest crossing {world.Crossings.Select(crossing => MathF.Sqrt(CrossingPlanner.SquaredDistance(crossing.Center, landmark.Center)) * world.Traversal.Scale.TileSize).DefaultIfEmpty(float.PositiveInfinity).Min()}");
            foreach (var entrance in landmark.Entrances) Assert.False(world.CanSpawnAt(entrance.X, entrance.Y));
            if (index == 0) continue;
            Assert.True(planned[index - 1].RouteDistance < landmark.RouteDistance);
            Assert.True(planned[index - 1].TargetDanger < landmark.TargetDanger);
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void ZeroDifficultyIsNotOverriddenByProgression(float progress)
    {
        Assert.Equal(0f, ProgressionPlanner.DangerAt(progress, 0f, 0f));
    }

    [Fact]
    public void TemplatesProduceDifferentPassablePavingPatterns()
    {
        var signatures = new HashSet<string>();
        foreach (LandmarkPattern pattern in Enum.GetValues<LandmarkPattern>())
        {
            var landmark = new WorldLandmark("Template", new(16, 16), 12f, Array.AsReadOnly(new[] { new TilePosition(4, 16), new TilePosition(28, 16) }))
            {
                Pattern = pattern,
            };
            var samples = new List<int>();
            for (int row = -12; row <= 12; row++)
                for (int column = -12; column <= 12; column++)
                {
                    var surface = LandmarkTemplate.SurfaceAt(landmark, column, row, 1f);
                    samples.Add(surface.HasValue ? (int)surface.Value : -1);
                    if (surface.HasValue) Assert.True(Biomes.Get(surface.Value).IsPassable);
                }
            Assert.Contains((int)BiomeId.MeridianInlay, samples);
            Assert.True(signatures.Add(string.Join(',', samples)));
            Assert.Equal(BiomeId.RuinCourt, LandmarkTemplate.SurfaceAt(landmark, 0f, 0f, 1f));
        }
    }
}