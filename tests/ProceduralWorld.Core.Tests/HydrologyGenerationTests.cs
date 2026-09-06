using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class HydrologyGenerationTests
{
    [Theory]
    [InlineData(ContinentShape.Island)]
    [InlineData(ContinentShape.Continent)]
    [InlineData(ContinentShape.Archipelago)]
    public void NaturalWaterBodiesAndRiverDiagnosticsMatchPublishedTerrain(ContinentShape shape)
    {
        var options = new WorldGenerationOptions { Shape = shape, Width = 512, Height = 320 };
        var result = WorldGenerator.GenerateDetailed(options);
        var hydrology = Assert.IsType<ProceduralWorld.Core.World.Hydrology.WorldHydrology>(result.Hydrology);

        Assert.NotEmpty(hydrology.Headwaters);
        Assert.NotEmpty(hydrology.Mouths);
        Assert.InRange(hydrology.Headwaters.Count, 1, options.RiverCount);
        Assert.True(hydrology.RiverTiles > hydrology.Headwaters.Count);
        Assert.True(hydrology.StreamTiles > 0);
        Assert.True(hydrology.OceanTiles > 0);
        Assert.Equal(hydrology.LakeTiles, result.Map.Tiles.ToArray().Count(tile => tile.Biome == BiomeId.Lake));
        Assert.Equal(hydrology.StreamTiles, result.Map.Tiles.ToArray().Count(tile => tile.Biome == BiomeId.Stream));
        Assert.Equal(hydrology.LakeTiles, hydrology.Lakes.Sum(lake => lake.TileCount));
        foreach (var lake in hydrology.Lakes)
        {
            Assert.Equal(BiomeId.Lake, result.Map[lake.Anchor.X, lake.Anchor.Y].Biome);
            Assert.True(result.Map[lake.Anchor.X, lake.Anchor.Y].ShoreDistance > 0f);
            Assert.NotEmpty(lake.Outlets);
            foreach (var outlet in lake.Outlets)
                Assert.True(result.Map[outlet.X, outlet.Y].RiverFlow > 0.1f);
        }
        foreach (var source in hydrology.Headwaters)
            Assert.True(result.Map[source.X, source.Y].RiverFlow > 0.1f);
    }

    [Fact]
    public void DisabledHydrologyHasNoNetworkOrFreshwater()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Width = 128, Height = 80, RiverCount = 0 });

        Assert.Null(result.Hydrology);
        Assert.DoesNotContain(result.Map.Tiles.ToArray(), tile => tile.RiverFlow > 0 || tile.Biome == BiomeId.Lake);
    }

    [Fact]
    public void EnclosedFreshwaterBelowSeaLevelDoesNotBecomeOceanBiome()
    {
        var sample = new ClimateSample(0.2f, 0.5f, 0.5f, 0f, 0f, 0f, true, 0f, 0f, 0f, 0f);

        Assert.Equal(BiomeId.Lake, BiomeClassifier.Classify(sample, new WorldGenerationOptions { SeaLevel = 0.4f }));
    }

    [Theory]
    [InlineData(0.2f, BiomeId.Stream, true)]
    [InlineData(0.49f, BiomeId.Stream, true)]
    [InlineData(0.75f, BiomeId.River, false)]
    public void SmallTributariesAreWadeableAndMatureRiversAreBlocked(float flow, BiomeId expected, bool passable)
    {
        var sample = new ClimateSample(0.6f, 0.5f, 0.6f, 12f, 0f, flow, false, 0f, 0f, 0.8f, 0f);
        var biome = BiomeClassifier.Classify(sample, new WorldGenerationOptions());

        Assert.Equal(expected, biome);
        Assert.Equal(passable, Biomes.Get(biome).IsPassable);
        Assert.True(Biomes.Get(biome).IsWater);
    }
}