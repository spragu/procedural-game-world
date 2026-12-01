using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class ResolutionIndependenceTests
{
    [Fact]
    public void CoastalBiomesStayWithinToleranceAtFixedPhysicalExtent()
    {
        const float extent = 1024f;
        int[] seeds = [1337, 42, 8128];
        int[] resolutions = [512, 1024, 2048];
        var shares = new List<(int Resolution, double Coastal, double Rocky)>();
        foreach (int resolution in resolutions)
        {
            double coastalShare = 0;
            double rockyShare = 0;
            foreach (int seed in seeds)
            {
                var map = WorldGenerator.Generate(new WorldGenerationOptions
                {
                    Seed = seed,
                    Size = new WorldSize(extent, extent, extent / resolution),
                });
                int land = 0, coastal = 0, rocky = 0;
                foreach (var tile in map.Tiles)
                {
                    if (tile.IsWater) continue;
                    land++;
                    if (tile.Biome is BiomeId.Beach or BiomeId.RockyShore or BiomeId.SaltMarsh) coastal++;
                    if (tile.Biome == BiomeId.RockyShore) rocky++;
                }
                coastalShare += 100.0 * coastal / land / seeds.Length;
                rockyShare += 100.0 * rocky / land / seeds.Length;
            }
            shares.Add((resolution, coastalShare, rockyShare));
        }

        string measurements = string.Join(", ", shares.Select(share =>
            $"{share.Resolution}: {share.Coastal:F3}% coastal, {share.Rocky:F3}% rocky"));
        Assert.True(shares.Max(share => share.Coastal) - shares.Min(share => share.Coastal) < 1.5, measurements);
        Assert.True(shares.Max(share => share.Rocky) - shares.Min(share => share.Rocky) < 0.15, measurements);
        Assert.True(shares.Min(share => share.Rocky) > 0.1, measurements);
    }
}
