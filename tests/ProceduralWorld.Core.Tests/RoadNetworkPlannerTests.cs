using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class RoadNetworkPlannerTests
{
    [Theory]
    [InlineData(1337, ContinentShape.Continent)]
    [InlineData(42, ContinentShape.Continent)]
    [InlineData(1337, ContinentShape.Island)]
    [InlineData(14, ContinentShape.Archipelago)]
    public void WatershedTerrainSupportsDistributedLandingsAndARegionalCycle(int seed, ContinentShape shape)
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
        {
            Seed = seed, Shape = shape, Gameplay = new GameplayProfile { CoastalLandingCount = 0 },
        }).Gameplay!;

        var tiles = world.Terrain.Tiles.ToArray();
        var terrain = new WorldMap(world.Terrain.Options, tiles);
        var network = RoadNetworkConstruction.Build(terrain, tiles, world.Profile, world.Entry, world.Landmark, 4,
            new RouteSearchWorkspace(world.Terrain.TileCount), default);

        Assert.Equal(4, network.Landings.Count);
        Assert.True(RoadNetworkPlanner.IsSimpleLoop(network.RegionalLoop.Tiles, world.Landmark.Center));
        Assert.All(network.Landings, landing => Assert.True(landing.TravelSecondsToCore > 0));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    public void CoastalLandingsShareARealRegionalCycleAndReachTheCore(int landingCount)
    {
        const int size = 128;
        var tiles = new WorldTile[size * size];
        for (int row = 0; row < size; row++)
            for (int column = 0; column < size; column++)
            {
                int shore = Math.Min(Math.Min(row, column), Math.Min(size - 1 - row, size - 1 - column));
                tiles[row * size + column] = new WorldTile(shore < 4 ? BiomeId.Ocean : BiomeId.Grassland,
                    shore < 4 ? 0.2f : 0.6f, 0.5f, 0.5f, Math.Max(0, shore - 3), 0f, 0f,
                    Math.Clamp(1f - MathF.Sqrt((column - 64) * (column - 64) + (row - 64) * (row - 64)) / 64f, 0f, 1f));
            }
        var profile = new GameplayProfile { WorldExtent = size, PlayerRadius = 0.5f, MinimumRouteWidth = 2f,
            ArenaExitWidth = 2f, ArenaRadius = 6f, MinimumLandmarkDistance = 20f };
        var map = new WorldMap(new WorldGenerationOptions { Width = size, Height = size }, tiles);
        var traversal = TraversalPlanner.Build(map, profile);
        var core = new WorldLandmark("Core", new(64, 64), 6f, []);
        var workspace = new RouteSearchWorkspace(map.TileCount);

        var network = RoadNetworkPlanner.Plan(traversal, new(12, 64), core, landingCount, workspace, default);

        Assert.Equal(landingCount, network.Landings.Count);
        Assert.Equal(landingCount * 2 + 1, network.Nodes.Count);
        Assert.Equal(landingCount * 3, network.Roads.Count);
        Assert.Equal(landingCount, network.Roads.Count(road => road.Kind == RoadKind.RegionalLoop));
        Assert.True(RoadNetworkPlanner.IsSimpleLoop(network.RegionalLoop.Tiles, core.Center));
        Assert.Equal(new TilePosition(12, 64), network.Landings[0].Center);
        Assert.All(network.Landings, landing =>
        {
            Assert.True(map[landing.Center.X, landing.Center.Y].ShoreDistance <= size * 0.125f);
            Assert.True(traversal.CanOccupy(landing.Center.X, landing.Center.Y, landing.SafeRadius + profile.PlayerRadius));
            var coast = Assert.Single(network.Roads, road => road.FromNodeId == landing.NodeId);
            var inward = Assert.Single(network.Roads, road => road.FromNodeId == coast.ToNodeId && road.Kind == RoadKind.InwardApproach);
            Assert.Equal(core.Center, inward.Route.Tiles[^1]);
            Assert.Equal(coast.Route.TravelSeconds + inward.Route.TravelSeconds, landing.TravelSecondsToCore);
        });
        foreach (var road in network.Roads)
        {
            Assert.Equal(network.Nodes.Single(node => node.Id == road.FromNodeId).Position, road.Route.Tiles[0]);
            Assert.Equal(network.Nodes.Single(node => node.Id == road.ToNodeId).Position, road.Route.Tiles[^1]);
            for (int index = 1; index < road.Route.Tiles.Count; index++)
                Assert.True(traversal.CanStep(road.Route.Tiles[index - 1], road.Route.Tiles[index], 1.5f));
        }
        Assert.InRange(network.ApproachTravelRatio, 1f, 3f);
        var repeated = RoadNetworkPlanner.Plan(traversal, new(12, 64), core, landingCount, workspace, default);
        Assert.Equal(network.RegionalLoop.Tiles, repeated.RegionalLoop.Tiles);
        Assert.Equal(network.Landings, repeated.Landings);
    }

    [Fact]
    public void DoubledBackPathsAndCyclesThatDoNotSurroundTheCoreAreRejected()
    {
        TilePosition[] square = [new(1, 1), new(2, 1), new(3, 1), new(3, 2), new(3, 3), new(2, 3), new(1, 3), new(1, 2), new(1, 1)];
        Assert.True(RoadNetworkPlanner.IsSimpleLoop(square, new(2, 2)));
        Assert.False(RoadNetworkPlanner.IsSimpleLoop(square, new(8, 8)));
        Assert.False(RoadNetworkPlanner.IsSimpleLoop([new(1, 1), new(2, 1), new(3, 1), new(2, 1), new(1, 1)], new(2, 2)));
    }
}