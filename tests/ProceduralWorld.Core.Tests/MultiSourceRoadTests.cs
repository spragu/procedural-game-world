using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class MultiSourceRoadTests
{
    [Fact]
    public void LandingsReachBothNearestSourcesThroughClearJunctions()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
        {
            Seed = 5, Gameplay = new GameplayProfile(), DifficultyStrength = 1f,
            DangerSources =
            [
                new() { Points = [new(.34f, .5f)], Falloff = .2f },
                new() { Points = [new(.65f, .46f), new(.66f, .54f)], Falloff = .2f },
            ],
        });
        var world = result.Gameplay!;
        var network = world.RoadNetwork!;
        var sources = DangerSourceLayout.From(result.Map)!;
        var destinations = new HashSet<int>();
        float clearance = world.Profile.MinimumRouteWidth / 2f + world.Profile.PlayerRadius;
        foreach (var landing in network.Landings)
        {
            var approach = Assert.Single(network.Roads, road => road.FromNodeId == landing.NodeId && road.Kind == RoadKind.CoastalApproach);
            var inward = Assert.Single(network.Roads, road => road.FromNodeId == approach.ToNodeId && road.Kind == RoadKind.InwardApproach);
            var destination = Assert.Single(network.Nodes, node => node.Id == inward.ToNodeId && node.Kind == RoadNodeKind.Core);
            Assert.Equal(sources.Nearest(landing.Center).Index, sources.Nearest(destination.Position).Index);
            Assert.Equal(approach.Route.Tiles[^1], inward.Route.Tiles[0]);
            Assert.Equal(destination.Position, inward.Route.Tiles[^1]);
            foreach (var road in new[] { approach, inward })
                for (int index = 1; index < road.Route.Tiles.Count; index++)
                    Assert.True(world.Traversal.CanStep(road.Route.Tiles[index - 1], road.Route.Tiles[index], clearance));
            destinations.Add(destination.Id);
        }

        Assert.Equal(2, destinations.Count);
        Assert.True(RoadNetworkPlanner.IsSimpleLoop(network.RegionalLoop.Tiles, sources.LoopCenter()));
        using var bytes = new MemoryStream();
        WorldArchiveWriter.Write(result, bytes, new() { SchemaVersion = 2 });
        bytes.Position = 0;
        var restored = WorldArchiveReader.Read(bytes);
        Assert.True(restored.VerifyIntegrity(out string? error), error);
        Assert.Equal(2, restored.Gameplay!.RoadNetwork!.Nodes.Count(node => node.Kind == RoadNodeKind.Core));
    }
}
