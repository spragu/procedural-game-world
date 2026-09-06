using System.Text.Json;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class RoadNetworkGenerationTests
{
    [Theory]
    [InlineData(1337, ContinentShape.Continent)]
    [InlineData(42, ContinentShape.Continent)]
    [InlineData(10, ContinentShape.Continent)]
    [InlineData(1337, ContinentShape.Island)]
    [InlineData(14, ContinentShape.Archipelago)]
    [InlineData(5, ContinentShape.Archipelago)]
    [InlineData(15, ContinentShape.Archipelago)]
    [InlineData(32, ContinentShape.Archipelago)]
    [InlineData(98, ContinentShape.Archipelago)]
    [InlineData(99, ContinentShape.Archipelago)]
    [InlineData(81, ContinentShape.Archipelago)]
    public void DistributedNetworkPreservesProgressionAndProtectsOnlyLandingsAndCrossings(int seed, ContinentShape shape)
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = seed, Shape = shape, Gameplay = new GameplayProfile() }).Gameplay!;
        var network = Assert.IsType<WorldRoadNetwork>(world.RoadNetwork);

        Assert.Equal(4, world.Landings.Count);
        Assert.Equal(world.Entry, world.Landings[0].Center);
        Assert.Equal(2, world.Routes.Count);
        Assert.Equal(3, world.Landmarks.Count);
        Assert.True(RoadNetworkPlanner.IsSimpleLoop(network.RegionalLoop.Tiles, world.Landmark.Center));
        Assert.All(network.RegionalLoop.Tiles, position => Assert.True(
            MathF.Sqrt(CrossingPlanner.SquaredDistance(position, world.Landmark.Center)) * world.Traversal.Scale.TileSize >
            world.Landmark.Radius + world.Profile.MinimumRouteWidth * 2f));
        Assert.True(network.Nodes.Where(node => node.Kind == RoadNodeKind.RegionalJunction).Select(node => node.RegionId).Distinct().Count() >= 2);
        Assert.All(world.Landings, landing =>
        {
            Assert.True(landing.RegionId > 0);
            Assert.True(world.CanPlayerSpawnAt(landing.Center.X, landing.Center.Y));
            Assert.False(world.CanSpawnAt(landing.Center.X, landing.Center.Y));
            Assert.True(world.Terrain[landing.Center.X, landing.Center.Y].Danger <= world.Profile.MaximumStarterDanger);
            Assert.Same(landing, world.LandingAt(landing.Center.X, landing.Center.Y));
        });
        Assert.Contains(network.RegionalLoop.Tiles, position => world.CanSpawnAt(position.X, position.Y) && world.Terrain[position.X, position.Y].Danger > 0.1f);
        foreach (var road in network.Roads)
            for (int index = 1; index < road.Route.Tiles.Count; index++)
                Assert.True(world.Traversal.CanStep(road.Route.Tiles[index - 1], road.Route.Tiles[index],
                    world.Profile.MinimumRouteWidth / 2f + world.Profile.PlayerRadius));
        Assert.Equal(4, world.Quality.CoastalLandings);
        Assert.Equal(network.RegionalLoop.Length, world.Quality.RegionalLoopLength);
        Assert.InRange(world.Quality.ApproachTravelRatio, 1f, 3f);
    }

    [Fact]
    public void SingleEntryModeAndNetworkReplayAreExplicit()
    {
        var options = new WorldGenerationOptions { Gameplay = new GameplayProfile() };
        var first = WorldGenerator.GenerateDetailed(options).Gameplay!;
        var repeated = WorldGenerator.GenerateDetailed(options).Gameplay!;
        Assert.Equal(JsonSerializer.Serialize(first.RoadNetwork), JsonSerializer.Serialize(repeated.RoadNetwork));
        Assert.Equal(WorldFingerprint.Compute(first.Terrain), WorldFingerprint.Compute(repeated.Terrain));

        var single = WorldGenerator.GenerateDetailed(options with { Gameplay = options.Gameplay with { CoastalLandingCount = 0 } }).Gameplay!;
        Assert.Null(single.RoadNetwork);
        Assert.Single(single.Landings);
        Assert.Equal(first.Landmark.Center, single.Landmark.Center);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(9)]
    public void InvalidLandingBudgetsAreRejected(int count) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameplayProfile { CoastalLandingCount = count }.Validate());
}