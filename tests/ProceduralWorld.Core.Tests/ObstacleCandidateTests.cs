using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Tests;

public sealed class ObstacleCandidateTests
{
    [Fact]
    public void VisitsEachCellIndependentlyOfVisitOrder()
    {
        var rule = Assert.Single(ScatterCatalogue.BuiltIn, item => item.Id == "temperate-forest");
        var layer = Assert.IsType<ArchetypeScatterLayer>(rule.Layers[0]);
        var grid = new ObstacleScatterGrid(rule.Id, 0, layer, 80f, 48f, 1337);
        var cells = Enumerable.Range(0, grid.Rows)
            .SelectMany(y => Enumerable.Range(0, grid.Columns).Select(x => (X: x, Y: y))).ToArray();

        var forward = cells.ToDictionary(cell => cell, cell => grid.Sample(cell.X, cell.Y));
        var reverse = cells.Reverse().ToDictionary(cell => cell, cell => grid.Sample(cell.X, cell.Y));
        var otherSeed = new ObstacleScatterGrid(rule.Id, 0, layer, 80f, 48f, 42);

        Assert.Contains(forward.Values, candidate => candidate is null);
        Assert.Contains(forward.Values, candidate => candidate is not null);
        Assert.Contains(cells, cell => forward[cell] != otherSeed.Sample(cell.X, cell.Y));
        foreach (var cell in cells)
        {
            var candidate = forward[cell];
            Assert.Equal(candidate, reverse[cell]);
            if (candidate is null) continue;
            Assert.InRange(candidate.WorldX, cell.X * layer.MinimumSpacing, (cell.X + 1) * layer.MinimumSpacing);
            Assert.InRange(candidate.WorldY, cell.Y * layer.MinimumSpacing, (cell.Y + 1) * layer.MinimumSpacing);
            Assert.InRange(candidate.Scale, 0.85f, 1.15f);
            Assert.InRange(candidate.Variant, 0, candidate.Archetype.Variants - 1);
        }
    }

    [Fact]
    public void AppliesTerrainAndDistanceFiltersAfterSamplingTheWorldGrid()
    {
        var terrain = TraversalTests.Terrain(16, 16, (x, _) => x == 0 ? BiomeId.Ocean :
            x > 7 ? BiomeId.BorealForest : BiomeId.TemperateForest);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { RegionCount = 1 });
        var regions = RegionPlanner.Build(traversal, new(8, 8));
        var reservations = new GameplayReservation[terrain.TileCount];
        for (int y = 0; y < terrain.Height; y++) reservations[terrain.Index(10, y)] = GameplayReservation.NetworkRoad;
        var layer = new ArchetypeScatterLayer([new(ObstacleCatalogue.BuiltIn["oak"], 1f)], 1f, 40f, 1f,
            new(0f, 0f), new(0.49f, 0.51f), new(7f, 11f), new(0f, 2f));
        var rule = new ScatterRule("filtered-forest", [BiomeId.BorealForest], Assert.Single(regions.Regions).Theme,
            new(0.49f, 0.72f), [layer]);

        var candidates = ObstacleCandidatePlanner.Build(regions, reservations, [rule], 1337, CancellationToken.None);
        Assert.NotEmpty(candidates);
        Assert.All(candidates, candidate => Assert.InRange((int)candidate.WorldX, 8, 11));
        Assert.Empty(ObstacleCandidatePlanner.Build(regions, new GameplayReservation[terrain.TileCount], [rule], 1337, CancellationToken.None));
        Assert.Empty(ObstacleCandidatePlanner.Build(regions, reservations, [rule with { Biomes = [BiomeId.Desert] }], 1337, CancellationToken.None));
    }
}
