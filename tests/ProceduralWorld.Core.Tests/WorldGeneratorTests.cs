using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldGeneratorTests
{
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
    [InlineData(ContinentShape.Island, 64, 40, "B64567265F9ED283DEA2F714919ECFF00A9AA46F4B26296167DCAEDB94430175")]
    [InlineData(ContinentShape.Continent, 64, 40, "3ABC86A3FD1849CBAD564888283154CE283E3A2EAD5C52B821953BF2198B718C")]
    [InlineData(ContinentShape.Archipelago, 64, 40, "84724135ADC7F7E3F9C39283EBC9AD4BB10099822D643D9581CB2FA9701ACA55")]
    [InlineData(ContinentShape.Continent, 256, 256, "6078145B054CAFF9AD717B34E6B3C9DD4900B20F8CD0EC89D8982BA719DE50B7")]
    public void FingerprintPreservesVersionOneBaseline(ContinentShape shape, int width, int height, string expected)
    {
        var options = new WorldGenerationOptions { Shape = shape, Width = width, Height = height };
        var map = WorldGenerator.Generate(options);

        Assert.Equal(expected, WorldFingerprint.Compute(map));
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