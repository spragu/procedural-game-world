using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class SitePlacementTests
{
    [Fact]
    public void ClearConnectedRegionCanHostASite()
    {
        var regions = Regions((_, _) => BiomeId.Grassland);
        Assert.True(SitePlacement.CanPlace(regions, new GameplayReservation[256], new(8, 8), 2f));
    }

    [Theory]
    [InlineData(GameplayReservation.NoSpawn)]
    [InlineData(GameplayReservation.PrimaryRoute)]
    [InlineData(GameplayReservation.AlternateRoute)]
    [InlineData(GameplayReservation.Arena)]
    [InlineData(GameplayReservation.Crossing)]
    [InlineData(GameplayReservation.Starter)]
    [InlineData(GameplayReservation.ObstacleKeepOut)]
    public void EntireFootprintMustAvoidReservedTiles(GameplayReservation reservation)
    {
        var regions = Regions((_, _) => BiomeId.Grassland);
        var reservations = new GameplayReservation[256];
        reservations[8 * 16 + 10] = reservation;

        Assert.Equal(GameplayReservation.None, reservations[8 * 16 + 8]);
        Assert.False(SitePlacement.CanPlace(regions, reservations, new(8, 8), 2f));
    }

    [Fact]
    public void TouchingReservedTileBoundsCountsAsOverlap()
    {
        var regions = Regions((_, _) => BiomeId.Grassland);
        var reservations = new GameplayReservation[256];
        reservations[8 * 16 + 11] = GameplayReservation.NoSpawn;

        Assert.True(SitePlacement.CanPlace(regions, reservations, new(8, 8), 2.4f));
        Assert.False(SitePlacement.CanPlace(regions, reservations, new(8, 8), 2.5f));
    }

    [Fact]
    public void WaterAndUnconnectedIslandsCannotHostSites()
    {
        var regions = Regions((column, _) => column == 8 ? BiomeId.River : BiomeId.Grassland);
        var reservations = new GameplayReservation[256];

        Assert.False(SitePlacement.CanPlace(regions, reservations, new(8, 8), 1f));
        Assert.False(SitePlacement.CanPlace(regions, reservations, new(6, 8), 2f));
        Assert.False(SitePlacement.CanPlace(regions, reservations, new(12, 8), 1f));
        Assert.True(SitePlacement.CanPlace(regions, reservations, new(3, 8), 1f));
    }

    [Fact]
    public void SiteMustStayInASingleRegion()
    {
        var terrain = TraversalTests.Terrain(16, 16, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { RegionCount = 2 });
        var regions = RegionPlanner.Build(traversal, new(2, 8));
        var reservations = new GameplayReservation[256];
        bool testedBoundary = false;
        for (int row = 3; row < 13; row++)
            for (int column = 3; column < 12; column++)
                if (regions.RegionAt(column, row) != regions.RegionAt(column + 1, row))
                {
                    testedBoundary = true;
                    Assert.False(SitePlacement.CanPlace(regions, reservations, new(column, row), 2f));
                }
        Assert.True(testedBoundary);
    }

    [Fact]
    public void PlacementChecksAreReadOnlyAndCancellable()
    {
        var regions = Regions((_, _) => BiomeId.Grassland);
        var reservations = new GameplayReservation[256];
        string before = WorldFingerprint.Compute(regions.Traversal.Terrain);
        SitePlacement.CanPlace(regions, reservations, new(8, 8), 2f);
        Assert.Equal(before, WorldFingerprint.Compute(regions.Traversal.Terrain));
        Assert.All(reservations, value => Assert.Equal(GameplayReservation.None, value));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => SitePlacement.CanPlace(regions, reservations, new(8, 8), 2f, cancellation.Token));
    }

    private static RegionMap Regions(Func<int, int, BiomeId> biome)
    {
        var terrain = TraversalTests.Terrain(16, 16, biome);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile with { RegionCount = 1 });
        return RegionPlanner.Build(traversal, new(2, 8));
    }
}
