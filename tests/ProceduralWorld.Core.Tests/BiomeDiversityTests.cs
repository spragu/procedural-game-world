using ProceduralWorld.Core.World;
using Xunit.Abstractions;

namespace ProceduralWorld.Core.Tests;

public sealed class BiomeDiversityTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(ContinentShape.Island)]
    [InlineData(ContinentShape.Continent)]
    [InlineData(ContinentShape.Archipelago)]
    public void EndgameBiomesHaveLandCoverageAcrossTheSeedCorpus(ContinentShape shape)
    {
        double minimumBlightShare = 1;
        for (int seed = 0; seed < 40; seed++)
        {
            var map = WorldGenerator.Generate(new WorldGenerationOptions
            {
                Seed = seed, Width = 512, Height = 512, Shape = shape,
            });
            int land = 0, blight = 0, secondary = 0;
            foreach (var tile in map.Tiles)
            {
                if (tile.IsWater) continue;
                land++;
                if (tile.Biome == BiomeId.Blightlands) blight++;
                if (tile.Biome is BiomeId.Volcanic or BiomeId.AshWaste) secondary++;
            }

            double blightShare = (double)blight / land;
            double secondaryShare = (double)secondary / land;
            minimumBlightShare = Math.Min(minimumBlightShare, blightShare);
            Assert.True(blightShare >= 0.005, $"{shape} seed {seed} has {blightShare:P3} Blightlands.");
            Assert.True(Math.Abs(blightShare - 0.04) <= 1.0 / land, $"{shape} seed {seed} has {blightShare:P3} Blightlands.");
            Assert.True(Math.Abs(secondaryShare - 0.06) <= 1.0 / land, $"{shape} seed {seed} has {secondaryShare:P3} volcanic and ash land.");
        }

        output.WriteLine($"{shape} minimum Blightlands share across 40 seeds was {minimumBlightShare:P3}.");
    }
}
