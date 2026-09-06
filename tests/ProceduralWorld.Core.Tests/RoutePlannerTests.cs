using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class RoutePlannerTests
{
    [Fact]
    public void ConstrainedRoadStaysOutsideTheCoreAndInsideItsRegionalCorridor()
    {
        var terrain = TraversalTests.Terrain(64, 64, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { WorldExtent = 64f });
        var workspace = new RouteSearchWorkspace(terrain.TileCount);
        bool Allowed(TilePosition position) => position.Y <= 32 &&
            (position.X - 32) * (position.X - 32) + (position.Y - 32) * (position.Y - 32) >= 16 * 16;

        var route = RoutePlanner.FindConstrained(traversal, new(8, 32), new(56, 32), 1f, workspace, Allowed);

        Assert.NotNull(route);
        Assert.All(route.Tiles, position => Assert.True(Allowed(position)));
        Assert.Contains(route.Tiles, position => position.Y <= 16);
        for (int index = 1; index < route.Tiles.Count; index++)
            Assert.True(traversal.CanStep(route.Tiles[index - 1], route.Tiles[index], 1f));
        Assert.Equal(route.Tiles, RoutePlanner.FindConstrained(traversal, new(8, 32), new(56, 32), 1f, workspace, Allowed)!.Tiles);
    }

    [Fact]
    public void RouteConstraintsCannotBeSkippedAtAnEndpointOrDiagonalCorner()
    {
        var terrain = TraversalTests.Terrain(16, 16, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile);
        var workspace = new RouteSearchWorkspace(terrain.TileCount);

        Assert.Null(RoutePlanner.FindConstrained(traversal, new(4, 4), new(8, 8), 0.5f, workspace,
            position => position.X < 8));
        Assert.Null(RoutePlanner.FindConstrained(traversal, new(4, 4), new(5, 5), 0.5f, workspace,
            position => position == new TilePosition(4, 4) || position == new TilePosition(5, 5)));
    }

    [Fact]
    public void RouteUsesARealCrossingAndMaintainsConfiguredClearance()
    {
        var terrain = TraversalTests.Terrain(32, 32, (column, row) => column == 16 && row is < 20 or > 24 ? BiomeId.River : BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { WorldExtent = 32f });
        var route = RoutePlanner.Find(traversal, new(4, 4), new(27, 4), radius: 1f);

        Assert.NotNull(route);
        Assert.Contains(route.Tiles, tile => tile.X == 16 && tile.Y is >= 21 and <= 23);
        Assert.All(route.Tiles, tile => Assert.True(traversal.CanOccupy(tile.X, tile.Y, 1f)));
        for (int index = 1; index < route.Tiles.Count; index++)
            Assert.True(traversal.CanStep(route.Tiles[index - 1], route.Tiles[index], 1f));
        Assert.Equal(route.Length / traversal.Profile.MovementSpeed, route.TravelSeconds);
    }

    [Fact]
    public void RouteCannotCrossAnUnbrokenWaterBarrier()
    {
        var terrain = TraversalTests.Terrain(16, 16, (column, _) => column == 8 ? BiomeId.Lake : BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile);

        Assert.Null(RoutePlanner.Find(traversal, new(4, 8), new(12, 8), radius: 0.5f));
    }

    [Fact]
    public void ExcludingThePrimaryCorridorProducesADistinctRoute()
    {
        var terrain = TraversalTests.Terrain(32, 32, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { WorldExtent = 32f });
        var primary = RoutePlanner.Find(traversal, new(4, 16), new(27, 16), radius: 1f)!;
        var excluded = primary.Tiles.Where(tile => tile.X is >= 8 and <= 23).Select(tile => terrain.Index(tile.X, tile.Y)).ToHashSet();
        var alternate = RoutePlanner.Find(traversal, new(4, 16), new(27, 16), radius: 1f, excluded);

        Assert.NotNull(alternate);
        Assert.DoesNotContain(alternate.Tiles, tile => excluded.Contains(terrain.Index(tile.X, tile.Y)));
        Assert.True(alternate.Length > primary.Length);
        Assert.Equal(alternate.Tiles, RoutePlanner.Find(traversal, new(4, 16), new(27, 16), 1f, excluded)!.Tiles);
    }
}