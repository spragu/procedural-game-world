using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldGeneratorTests
{
    [Fact]
    public void PhysicalSizeDerivesRasterAndPreservesMatchingLegacyRecipe()
    {
        var large = new WorldGenerationOptions
        {
            Size = new WorldSize(4096f, 4096f, 2f),
            Gameplay = new GameplayProfile(),
        };
        large.Validate();
        Assert.Equal(2048, large.Width);
        Assert.Equal(2048, large.Height);

        var legacy = new WorldGenerationOptions { Gameplay = new GameplayProfile() };
        var explicitSize = legacy with { Size = new WorldSize(1024f, 640f, 2f) };
        var oldWorld = WorldGenerator.GenerateDetailed(legacy);
        var newWorld = WorldGenerator.GenerateDetailed(explicitSize);

        Assert.True(oldWorld.Map.Tiles.SequenceEqual(newWorld.Map.Tiles));
        Assert.Equal(oldWorld.Map.Scale, newWorld.Map.Scale);
    }

    [Fact]
    public void PhysicalSizeRejectsFractionalRaster()
    {
        var options = new WorldGenerationOptions { Size = new WorldSize(320f, 192f, 5f) };
        Assert.Throws<ArgumentOutOfRangeException>(options.Validate);
    }

    [Fact]
    public void ElderglenLandmassPassesReproducePinnedFingerprints()
    {
        var recipe = new WorldGenerationOptions
        {
            Seed = -50501562, Width = 2048, Height = 2048, Shape = ContinentShape.Continent,
            OceanRim = 0.18f, SeaLevel = 0.42f, TerrainScale = 2.6f, CoastWarp = 0.34f,
            MountainStrength = 0.42f, LatitudeStrength = 0.85f, TemperatureBias = 0f, MoistureBias = 0f,
            RiverCount = 42, TransitionSoftness = 0.055f, DifficultyStrength = 0.85f,
            DifficultyCurve = 2.1f, DifficultyWarp = 0.48f,
            Gameplay = new GameplayProfile
            {
                WorldExtent = 1024f, PlayerRadius = 1f, MovementSpeed = 6f, MinimumRouteWidth = 6f,
                ArenaRadius = 24f, ArenaExitWidth = 8f, MinimumLandmarkDistance = 80f,
                MaximumStarterDanger = 0.16f, RegionCount = 12, SitesPerRegion = 3,
                MinimumSiteSpacing = 48f, CoastalLandingCount = 4,
            },
        };

        var actual = WorldGenerator.FingerprintLandmass(recipe);
        Assert.Equal(
            [
                ("mask", "D27CB81ED76D6254EEE85688F99187BD842051121F1CFC23ADE400CE8AAB603F"),
                ("elevation", "194B00348FEB2C35AC19C5C426D98962A5231D71C8D6B35AEFA720162CE52761"),
                ("sea level", "2C6EBDB8DAF1F93A2CC20C72EE4B767FFD14DB7A6B631FDD7CC92B22A7881403"),
            ],
            actual);
    }

    public static TheoryData<int, ContinentShape> SeedCorpus()
    {
        int[] seeds = [1337, 0, 1, -1, int.MinValue, int.MaxValue, 42, 8128,
            17, 101, 202, 303, 404, 555, 987, 1024, 2048, 4096, 7777, -42, -8128, 65535, 100003, 20260905];
        var cases = new TheoryData<int, ContinentShape>();
        foreach (int seed in seeds)
            foreach (ContinentShape shape in Enum.GetValues<ContinentShape>())
                cases.Add(seed, shape);
        return cases;
    }

    [Theory]
    [MemberData(nameof(SeedCorpus))]
    public void SameSeedAndOptionsReproduceEveryTile(int seed, ContinentShape shape)
    {
        var options = new WorldGenerationOptions { Seed = seed, Shape = shape, Width = 64, Height = 40 };

        var first = WorldGenerator.Generate(options);
        var second = WorldGenerator.Generate(options);

        Assert.Equal(first.Tiles.ToArray(), second.Tiles.ToArray());
        Assert.Equal(WorldFingerprint.Compute(first), WorldFingerprint.Compute(second));
        Assert.Equal(options.Width * options.Height, first.TileCount);
        Assert.Equal(WorldGenerator.AlgorithmVersion, first.GeneratorVersion);
        foreach (var tile in first.Tiles)
        {
            Assert.True(Enum.IsDefined(tile.Biome));
            Assert.InRange(tile.Elevation, 0f, 1f);
            Assert.InRange(tile.Temperature, 0f, 1f);
            Assert.InRange(tile.Moisture, 0f, 1f);
            Assert.InRange(tile.RiverFlow, 0f, 1f);
            Assert.InRange(tile.Danger, 0f, 1f);
        }
    }

    [Theory]
    [InlineData(ContinentShape.Island, 64, 40)]
    [InlineData(ContinentShape.Continent, 64, 40)]
    [InlineData(ContinentShape.Archipelago, 64, 40)]
    [InlineData(ContinentShape.Continent, 256, 256)]
    public void DifferentSeedsProduceDifferentTerrainFingerprints(ContinentShape shape, int width, int height)
    {
        var options = new WorldGenerationOptions { Shape = shape, Width = width, Height = height };
        var map = WorldGenerator.Generate(options);

        var different = WorldGenerator.Generate(options with { Seed = options.Seed + 1 });
        Assert.NotEqual(WorldFingerprint.Compute(map), WorldFingerprint.Compute(different));
    }

    [Theory]
    [InlineData(16, 16)]
    [InlineData(16, 65)]
    [InlineData(65, 16)]
    public void MinimumAndRectangularMapsRemainSupported(int width, int height)
    {
        var map = WorldGenerator.Generate(new WorldGenerationOptions { Width = width, Height = height });

        Assert.Equal(width * height, map.TileCount);
        Assert.True(map.TryGet(width - 1, height - 1, out _));
        Assert.False(map.TryGet(width, height, out _));
    }

    [Fact]
    public void ZeroRiverCountDisablesFreshwaterGeneration()
    {
        var map = WorldGenerator.Generate(new WorldGenerationOptions { Width = 128, Height = 80, RiverCount = 0 });

        foreach (var tile in map.Tiles)
        {
            Assert.Equal(0f, tile.RiverFlow);
            Assert.NotEqual(BiomeId.River, tile.Biome);
            Assert.NotEqual(BiomeId.Lake, tile.Biome);
        }
    }

    [Fact]
    public void ZeroDifficultyDisablesDanger()
    {
        var map = WorldGenerator.Generate(new WorldGenerationOptions { Width = 64, Height = 40, DifficultyStrength = 0f });

        foreach (var tile in map.Tiles)
        {
            Assert.Equal(0f, tile.Danger);
            Assert.Equal(DangerTier.Safe, tile.Tier);
            Assert.DoesNotContain(tile.Biome, new[] { BiomeId.AshWaste, BiomeId.Volcanic, BiomeId.Blightlands });
        }
    }
}
