using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class RouteWorkspaceTests
{
    [Fact]
    public void ReusedSearchStorageMatchesFreshSearchesAcrossSuccessAndFailure()
    {
        var terrain = TraversalTests.Terrain(32, 32, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { WorldExtent = 32f });
        var workspace = new RouteSearchWorkspace(terrain.TileCount);
        var costs = workspace.Costs;
        var parents = workspace.Parents;
        var start = new TilePosition(4, 16);
        var destination = new TilePosition(27, 16);
        var barrier = Enumerable.Range(0, 32).Select(row => terrain.Index(16, row)).ToHashSet();

        for (int iteration = 0; iteration < 3; iteration++)
        {
            var expected = RoutePlanner.Find(traversal, start, destination, 1f);
            var actual = RoutePlanner.FindWithWorkspace(traversal, start, destination, 1f, workspace);
            Assert.NotNull(actual);
            Assert.Equal(expected!.Tiles, actual.Tiles);
            Assert.Equal(expected.Length, actual.Length);
            Assert.Null(RoutePlanner.FindWithWorkspace(traversal, start, destination, 1f, workspace, barrier));
            Assert.Same(costs, workspace.Costs);
            Assert.Same(parents, workspace.Parents);
        }
    }

    [Fact]
    public void CancelledSearchDoesNotPoisonAReusedWorkspace()
    {
        var terrain = TraversalTests.Terrain(32, 32, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { WorldExtent = 32f });
        var workspace = new RouteSearchWorkspace(terrain.TileCount);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => RoutePlanner.FindWithWorkspace(
            traversal, new(4, 4), new(27, 27), 1f, workspace, cancellationToken: cancellation.Token));
        Assert.NotNull(RoutePlanner.FindWithWorkspace(traversal, new(4, 4), new(27, 27), 1f, workspace));
    }

    [Fact]
    public void IncorrectlySizedWorkspaceIsRejected()
    {
        var terrain = TraversalTests.Terrain(16, 16, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile);

        Assert.Throws<ArgumentException>(() => RoutePlanner.FindWithWorkspace(
            traversal, new(4, 4), new(12, 12), 1f, new RouteSearchWorkspace(16)));
    }
}