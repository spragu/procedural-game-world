using ProceduralWorld.Core.World;
using Xunit.Abstractions;

namespace ProceduralWorld.Core.Tests;

public sealed class BiomeDiversityTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(ContinentShape.Island)]
    [InlineData(ContinentShape.Continent)]
    [InlineData(ContinentShape.Archipelago)]
    public void EndgameAndNaturalBiomesHaveLandCoverageAcrossTheSeedCorpus(ContinentShape shape)
    {
        double minimumBlightShare = 1;
        double maximumGlacierShare = 0;
        var naturalBiomes = Enum.GetValues<BiomeId>()
            .Where(biome => biome <= BiomeId.Blightlands && !Biomes.Get(biome).IsWater)
            .ToArray();
        var counts = new int[Enum.GetValues<BiomeId>().Length];
        var present = new HashSet<BiomeId>();
        for (int seed = 0; seed < 40; seed++)
        {
            var map = WorldGenerator.Generate(new WorldGenerationOptions
            {
                Seed = seed, Width = 512, Height = 512, Shape = shape,
            });
            Array.Clear(counts);
            int land = 0;
            foreach (var tile in map.Tiles)
            {
                if (tile.IsWater) continue;
                land++;
                counts[(int)tile.Biome]++;
            }

            int blight = counts[(int)BiomeId.Blightlands];
            int secondary = counts[(int)BiomeId.Volcanic] + counts[(int)BiomeId.AshWaste];
            double blightShare = (double)blight / land;
            double secondaryShare = (double)secondary / land;
            minimumBlightShare = Math.Min(minimumBlightShare, blightShare);
            maximumGlacierShare = Math.Max(maximumGlacierShare, (double)counts[(int)BiomeId.Glacier] / land);
            Assert.True(blightShare >= 0.005, $"{shape} seed {seed} has {blightShare:P3} Blightlands.");
            Assert.True(Math.Abs(blightShare - 0.04) <= 1.0 / land, $"{shape} seed {seed} has {blightShare:P3} Blightlands.");
            Assert.True(Math.Abs(secondaryShare - 0.06) <= 1.0 / land, $"{shape} seed {seed} has {secondaryShare:P3} volcanic and ash land.");
            foreach (BiomeId biome in naturalBiomes)
                if (counts[(int)biome] > 0)
                    present.Add(biome);
        }

        output.WriteLine($"{shape} across 40 seeds: minimum Blightlands {minimumBlightShare:P3}, maximum glacier {maximumGlacierShare:P3}.");
        var missing = naturalBiomes.Where(biome => !present.Contains(biome)).ToArray();
        Assert.True(missing.Length == 0, $"{shape} biomes absent across all 40 worlds: {string.Join(", ", missing)}");
    }
}
