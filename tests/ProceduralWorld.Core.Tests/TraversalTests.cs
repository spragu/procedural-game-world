using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class TraversalTests
{
    [Theory]
    [InlineData(BiomeId.DeepOcean, 0f)]
    [InlineData(BiomeId.Ocean, 0f)]
    [InlineData(BiomeId.Lake, 0f)]
    [InlineData(BiomeId.River, 0f)]
    [InlineData(BiomeId.ShallowWater, 0.65f)]
    [InlineData(BiomeId.CoralReef, 0.60f)]
    [InlineData(BiomeId.Stream, 0.75f)]
    [InlineData(BiomeId.Glacier, 0.80f)]
    [InlineData(BiomeId.Grassland, 1f)]
    public void SharedTraversalTableControlsWalkingAndSpeed(BiomeId biome, float multiplier)
    {
        var map = Terrain(16, 16, (_, _) => biome);
        var traversal = TraversalPlanner.Build(map, SmallProfile);
        Assert.Equal(multiplier > 0f, traversal.CanOccupy(8, 8));
        Assert.Equal(multiplier, traversal.TerrainSpeedMultiplierAt(8, 8));
        Assert.Equal(biome == BiomeId.Grassland, traversal.Rules.AllowsSiteOrLanding(biome));
    }

    [Fact]
    public void RoutesCanCrossGlacierAndAccountForSlowerTravel()
    {
        var map = Terrain(16, 16, (x, _) => x == 8 ? BiomeId.Glacier : BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(map, SmallProfile);
        var route = RoutePlanner.Find(traversal, new(3, 8), new(12, 8), SmallProfile.PlayerRadius);
        Assert.NotNull(route);
        Assert.Contains(new TilePosition(8, 8), route.Tiles);
        Assert.InRange(route.TravelSeconds * SmallProfile.MovementSpeed, 9.24f, 9.26f);
        var regions = RegionPlanner.Build(traversal, new(3, 8));
        Assert.False(SitePlacement.CanPlace(regions, new GameplayReservation[map.TileCount], new(8, 8), 1f));
    }

    internal static GameplayProfile SmallProfile => new()
    {
        WorldExtent = 16f,
        PlayerRadius = 0.5f,
        MinimumRouteWidth = 2f,
        ArenaRadius = 3f,
        ArenaExitWidth = 2f,
        MinimumLandmarkDistance = 6f,
        RegionCount = 3,
        CoastalLandingCount = 0,
    };

    internal static WorldMap Terrain(int width, int height, Func<int, int, BiomeId> biome)
    {
        var options = new WorldGenerationOptions { Width = width, Height = height };
        var tiles = new WorldTile[width * height];
        for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
                tiles[row * width + column] = new WorldTile(biome(column, row), 0.5f, 0.5f, 0.5f, column, 0f, 0f, column / (float)width);
        return new WorldMap(options, tiles);
    }

    [Fact]
    public void PhysicalExtentIsIndependentOfRasterResolution()
    {
        var profile = new GameplayProfile();
        var first = profile.GetScale(Terrain(512, 320, (_, _) => BiomeId.Grassland));
        var second = profile.GetScale(Terrain(1024, 640, (_, _) => BiomeId.Grassland));

        Assert.Equal(1024f, first.Width);
        Assert.Equal(640f, first.Height);
        Assert.Equal(first.Width, second.Width);
        Assert.Equal(first.Height, second.Height);
        Assert.Equal(first.TileSize / 2f, second.TileSize);
    }

    [Fact]
    public void DefaultGameplayProfileUsesSharedScale()
    {
        var profile = new GameplayProfile();
        Assert.Equal(0.35f, profile.PlayerRadius);
        Assert.Equal(7f, profile.MovementSpeed);
        Assert.Equal(6f, profile.MinimumRouteWidth);
        Assert.Equal(24f, profile.ArenaRadius);
        Assert.Equal(8f, profile.ArenaExitWidth);
        Assert.Equal(1.1f, GameplayScale.Default.MinimumObstacleGap);
    }

    [Fact]
    public void CoarseGameplayRasterIsRejectedWithoutChangingAtlasSupport()
    {
        var map = Terrain(16, 16, (_, _) => BiomeId.Grassland);
        Assert.Throws<ArgumentException>(() => TraversalPlanner.Build(map, new GameplayProfile()));
        Assert.Equal(256, WorldGenerator.Generate(map.Options).TileCount);
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(0.35f)]
    public void TwoUnitTilesSupportSmallerActors(float radius)
    {
        var profile = SmallProfile with { WorldExtent = 32f, PlayerRadius = radius };
        var map = Terrain(16, 16, (column, _) => column == 8 ? BiomeId.River : BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(map, profile);

        Assert.Equal(2f, traversal.Scale.TileSize);
        Assert.True(traversal.CanOccupy(7, 8));
        Assert.False(traversal.CanOccupy(8, 8));
    }

    [Fact]
    public void TilesWiderThanMinimumRouteAreRejected()
    {
        var profile = SmallProfile with { WorldExtent = 32f, PlayerRadius = 0.35f, MinimumRouteWidth = 1.5f };
        var map = Terrain(16, 16, (_, _) => BiomeId.Grassland);

        Assert.Throws<ArgumentException>(() => profile.GetScale(map));
    }

    [Fact]
    public void WaterAndMapEdgesLimitPlayerClearance()
    {
        var map = Terrain(16, 16, (column, _) => column == 8 ? BiomeId.River : BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(map, SmallProfile);

        Assert.Equal(0f, traversal.ClearanceAt(8, 8));
        Assert.Equal(0.5f, traversal.ClearanceAt(7, 8));
        Assert.Equal(1.5f, traversal.ClearanceAt(6, 8));
        Assert.Equal(0.5f, traversal.ClearanceAt(0, 8));
        Assert.False(traversal.CanOccupy(8, 8));
        Assert.False(traversal.CanOccupy(-1, 8));
        Assert.False(traversal.CanOccupy(7, 8, radius: 0.6f));
        Assert.True(traversal.CanOccupy(6, 8, radius: 0.6f));
    }

    [Fact]
    public void DiagonalStepCannotCutBlockedCorners()
    {
        var map = Terrain(16, 16, (column, row) =>
            (column == 7 && row == 8) || (column == 8 && row == 7) ? BiomeId.River : BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(map, SmallProfile);

        Assert.True(traversal.CanOccupy(7, 7));
        Assert.True(traversal.CanOccupy(8, 8));
        Assert.False(traversal.CanStep(new(7, 7), new(8, 8)));
        Assert.True(traversal.CanStep(new(5, 5), new(6, 6)));
        Assert.False(traversal.CanStep(new(5, 5), new(7, 5)));
    }

    [Fact]
    public void OneCellCorridorDoesNotFitALargerActor()
    {
        var map = Terrain(16, 16, (column, _) => column == 8 ? BiomeId.Grassland : BiomeId.RockyShore);
        var blocked = Terrain(16, 16, (column, _) => column == 8 ? BiomeId.Grassland : BiomeId.Lake);
        var traversal = TraversalPlanner.Build(blocked, SmallProfile);

        Assert.True(traversal.CanOccupy(8, 8));
        Assert.False(traversal.CanOccupy(8, 8, 0.75f));
        Assert.True(TraversalPlanner.Build(map, SmallProfile).CanOccupy(8, 8, 0.75f));
    }

    [Fact]
    public void ClearanceMatchesBruteForceConservativeDistance()
    {
        var map = Terrain(16, 16, (column, row) => (column * 17 + row * 7) % 23 == 0 ? BiomeId.Lake : BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(map, SmallProfile);

        for (int row = 0; row < map.Height; row++)
        {
            for (int column = 0; column < map.Width; column++)
            {
                int expected = Math.Min(Math.Min(column + 1, map.Width - column), Math.Min(row + 1, map.Height - row));
                for (int obstacleY = 0; obstacleY < map.Height; obstacleY++)
                    for (int obstacleX = 0; obstacleX < map.Width; obstacleX++)
                        if (!Biomes.Get(map[obstacleX, obstacleY].Biome).IsPassable)
                            expected = Math.Min(expected, Math.Max(Math.Abs(column - obstacleX), Math.Abs(row - obstacleY)));
                Assert.Equal(Math.Max(0f, expected - 0.5f), traversal.ClearanceAt(column, row));
            }
        }
    }

    [Fact]
    public void AnalysisPreservesTerrainAndHonorsCancellation()
    {
        var map = Terrain(16, 16, (_, _) => BiomeId.Grassland);
        string before = WorldFingerprint.Compute(map);
        TraversalPlanner.Build(map, SmallProfile);
        Assert.Equal(before, WorldFingerprint.Compute(map));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => TraversalPlanner.Build(map, SmallProfile, cancellation.Token));
    }

    [Fact]
    public void ProfileRejectsInvalidPhysicalDimensions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => (SmallProfile with { WorldExtent = float.NaN }).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => (SmallProfile with { PlayerRadius = float.PositiveInfinity }).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => (SmallProfile with { MovementSpeed = 0f }).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => (SmallProfile with { MinimumRouteWidth = 0.5f }).Validate());
        (SmallProfile with { RegionCount = 100 }).Validate();
        Assert.Throws<ArgumentOutOfRangeException>(() => (SmallProfile with { RegionCount = GameplayProfile.MaximumRegionCount + 1 }).Validate());
    }
}
