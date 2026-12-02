using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class GameplayQualityTests
{
    public static TheoryData<string, float> NonFiniteProfiles()
    {
        var cases = new TheoryData<string, float>();
        foreach (var property in typeof(GameplayProfile).GetProperties().Where(property => property.PropertyType == typeof(float)))
            foreach (float value in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity }) cases.Add(property.Name, value);
        return cases;
    }

    public static TheoryData<string> ProfileProperties()
    {
        var cases = new TheoryData<string>();
        foreach (var property in typeof(GameplayProfile).GetProperties()) cases.Add(property.Name);
        return cases;
    }

    [Theory]
    [MemberData(nameof(NonFiniteProfiles))]
    public void NonFinitePhysicalParametersAreRejectedBeforeGeneration(string propertyName, float value)
    {
        var profile = new GameplayProfile();
        typeof(GameplayProfile).GetProperty(propertyName)!.SetValue(profile, value);
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WorldGenerationOptions { Gameplay = profile }.Validate());
        Assert.Equal(propertyName, exception.ParamName);
    }

    [Theory]
    [MemberData(nameof(ProfileProperties))]
    public void EveryGameplayProfileFieldContributesToWorldIdentity(string propertyName)
    {
        var profile = new GameplayProfile();
        var changed = profile with { };
        var property = typeof(GameplayProfile).GetProperty(propertyName)!;
        property.SetValue(changed, property.GetValue(profile) switch
        {
            float number => number + 0.01f,
            int count => (object)(count + 1),
            bool flag => !flag,
            WorldObstacleLayers => WorldObstacleLayers.Low,
            null when propertyName == nameof(GameplayProfile.ContentDensity) => new GameplayContentDensity(),
            null when propertyName == nameof(GameplayProfile.ArenaCoverTemplate) => "offset-walls",
            _ => throw new InvalidOperationException(propertyName),
        });
        var options = new WorldGenerationOptions { Width = 16, Height = 16, Gameplay = profile };
        var tiles = new WorldTile[256];
        Assert.NotEqual(WorldFingerprint.Compute(new WorldMap(options, tiles)),
            WorldFingerprint.Compute(new WorldMap(options with { Gameplay = changed }, tiles)));
    }

    [Fact]
    public void DensityAreasContributeToWorldIdentityAndRejectInvalidValues()
    {
        var density = new GameplayContentDensity();
        var profile = new GameplayProfile { ContentDensity = density };
        var options = new WorldGenerationOptions { Width = 16, Height = 16, Gameplay = profile };
        var tiles = new WorldTile[256];
        string fingerprint = WorldFingerprint.Compute(new WorldMap(options, tiles));
        foreach (var field in typeof(GameplayContentDensity).GetProperties().Where(field => field.PropertyType == typeof(double)))
        {
            var changed = density with { };
            field.SetValue(changed, (double)field.GetValue(density)! + 1);
            Assert.NotEqual(fingerprint,
                WorldFingerprint.Compute(new WorldMap(options with { Gameplay = profile with { ContentDensity = changed } }, tiles)));
            field.SetValue(changed, double.NaN);
            Assert.Throws<ArgumentOutOfRangeException>(() => (profile with { ContentDensity = changed }).Validate());
        }
        Assert.NotEqual(fingerprint, WorldFingerprint.Compute(new WorldMap(options with
        {
            Gameplay = profile with { ContentDensity = density with { SiteDensityVariation = .85 } },
        }, tiles)));
    }

    [MultiCoreFact]
    public void CompleteLayoutReproducesAcrossWorkerCounts()
    {
        var options = new WorldGenerationOptions { Gameplay = new GameplayProfile() };
        var serial = WorldGenerator.GenerateDetailed(options, new WorldGenerationExecutionOptions { MaxDegreeOfParallelism = 1 });
        var parallel = WorldGenerator.GenerateDetailed(options, new WorldGenerationExecutionOptions { MaxDegreeOfParallelism = 2 });
        Assert.Equal(WorldFingerprint.Compute(serial.Map), WorldFingerprint.Compute(parallel.Map));
        Assert.Equal(serial.Gameplay!.Entry, parallel.Gameplay!.Entry);
        Assert.Equal(serial.Gameplay.Landmark.Center, parallel.Gameplay.Landmark.Center);
        Assert.Equal(serial.Gameplay.Regions.Labels.ToArray(), parallel.Gameplay.Regions.Labels.ToArray());
        Assert.Equal(serial.Gameplay.Reservations.ToArray(), parallel.Gameplay.Reservations.ToArray());
        for (int route = 0; route < serial.Gameplay.Routes.Count; route++)
            Assert.Equal(serial.Gameplay.Routes[route].Tiles, parallel.Gameplay.Routes[route].Tiles);
    }

    [Fact]
    public void ConstructedTerrainHasFinalSlopesAndProtectedCrossings()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = 42, Gameplay = new GameplayProfile() });
        var map = result.Map;
        var gameplay = result.Gameplay!;
        int bridges = 0;
        for (int row = 0; row < map.Height; row++)
        {
            for (int column = 0; column < map.Width; column++)
            {
                var tile = map[column, row];
                float deltaX = (map.Clamped(column + 1, row).Elevation - map.Clamped(column - 1, row).Elevation) * 0.5f;
                float deltaY = (map.Clamped(column, row + 1).Elevation - map.Clamped(column, row - 1).Elevation) * 0.5f;
                Assert.InRange(Math.Abs(tile.Slope - MathF.Sqrt(deltaX * deltaX + deltaY * deltaY)), 0f, 1f / 8192f);
                if (tile.Biome == BiomeId.RiverBridge)
                {
                    bridges++;
                    Assert.False(gameplay.CanSpawnAt(column, row));
                }
            }
        }
        Assert.True(bridges > 0);
        Assert.True(gameplay.CanSpawnAt(gameplay.Landmark.Center.X, gameplay.Landmark.Center.Y));
        foreach (var entrance in gameplay.Landmark.Entrances) Assert.False(gameplay.CanSpawnAt(entrance.X, entrance.Y));
    }

    [Fact]
    public void AlternateRouteDoesNotReusePrimaryTravelCorridor()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        var gameplay = result.Gameplay!;
        var primaryInterior = gameplay.Routes[0].Tiles.Where(position =>
            Distance(position, gameplay.Entry) > gameplay.Profile.MinimumRouteWidth * 4f &&
            Distance(position, gameplay.Landmark.Center) > gameplay.Profile.ArenaRadius + gameplay.Profile.MinimumRouteWidth * 2f).ToHashSet();
        Assert.NotEmpty(primaryInterior);
        Assert.DoesNotContain(gameplay.Routes[1].Tiles, primaryInterior.Contains);

        float Distance(TilePosition first, TilePosition second) =>
            MathF.Sqrt(CrossingPlanner.SquaredDistance(first, second)) * gameplay.Traversal.Scale.TileSize;
    }

    [Theory]
    [InlineData("gameplay crossings", 9)]
    [InlineData("gameplay progression", 10)]
    [InlineData("gameplay construction", 11)]
    [InlineData("gameplay regions", 12)]
    [InlineData("gameplay sites and encounters", 13)]
    [InlineData("gameplay obstacles", 14)]
    [InlineData("gameplay final traversal", 15)]
    [InlineData("gameplay obstacle validation", 16)]
    public void CancellationAtGameplayStageDoesNotPublishAWorld(string pass, int completedPasses)
    {
        using var cancellation = new CancellationTokenSource();
        var progress = new CancelAtGameplay(cancellation, pass);
        Assert.Throws<OperationCanceledException>(() => WorldGenerator.GenerateDetailed(
            new WorldGenerationOptions { Gameplay = new GameplayProfile() },
            progress: progress, cancellationToken: cancellation.Token));
        Assert.Equal(new WorldGenerationProgress(pass, completedPasses, 17), progress.Last);
    }

    private sealed class CancelAtGameplay(CancellationTokenSource cancellation, string pass) : IProgress<WorldGenerationProgress>
    {
        public WorldGenerationProgress Last { get; private set; }
        public void Report(WorldGenerationProgress value)
        {
            Last = value;
            if (value.Pass == pass) cancellation.Cancel();
        }
    }
}
