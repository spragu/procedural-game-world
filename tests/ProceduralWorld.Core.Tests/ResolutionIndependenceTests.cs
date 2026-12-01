using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class ResolutionIndependenceTests
{
    [Fact]
    public void LandBiomeSharesStayWithinToleranceAtFixedPhysicalExtent()
    {
        const float extent = 1024f;
        int[] seeds = [1337, 42, 8128];
        int[] resolutions = [512, 1024, 2048];
        var shares = new List<(int Resolution, double Coastal, double Rocky, double Forest, double Marsh, double Badlands)>();
        foreach (int resolution in resolutions)
        {
            double coastalShare = 0;
            double rockyShare = 0;
            double forestShare = 0;
            double marshShare = 0;
            double badlandsShare = 0;
            foreach (int seed in seeds)
            {
                var map = WorldGenerator.Generate(new WorldGenerationOptions
                {
                    Seed = seed,
                    Size = new WorldSize(extent, extent, extent / resolution),
                });
                int land = 0, coastal = 0, rocky = 0, forest = 0, marsh = 0, badlands = 0;
                foreach (var tile in map.Tiles)
                {
                    if (tile.IsWater) continue;
                    land++;
                    if (tile.Biome is BiomeId.Beach or BiomeId.RockyShore or BiomeId.SaltMarsh) coastal++;
                    if (tile.Biome == BiomeId.RockyShore) rocky++;
                    if (tile.Biome is BiomeId.BorealForest or BiomeId.TemperateForest or BiomeId.Rainforest) forest++;
                    if (tile.Biome == BiomeId.Marsh) marsh++;
                    if (tile.Biome == BiomeId.Badlands) badlands++;
                }
                coastalShare += 100.0 * coastal / land / seeds.Length;
                rockyShare += 100.0 * rocky / land / seeds.Length;
                forestShare += 100.0 * forest / land / seeds.Length;
                marshShare += 100.0 * marsh / land / seeds.Length;
                badlandsShare += 100.0 * badlands / land / seeds.Length;
            }
            shares.Add((resolution, coastalShare, rockyShare, forestShare, marshShare, badlandsShare));
        }

        string measurements = string.Join(", ", shares.Select(share =>
            $"{share.Resolution}: {share.Coastal:F3}% coastal, {share.Rocky:F3}% rocky, " +
            $"{share.Forest:F3}% forest, {share.Marsh:F3}% marsh, {share.Badlands:F3}% badlands"));
        Assert.True(shares.Max(share => share.Coastal) - shares.Min(share => share.Coastal) < 1.5, measurements);
        Assert.True(shares.Max(share => share.Rocky) - shares.Min(share => share.Rocky) < 0.15, measurements);
        Assert.True(shares.Min(share => share.Rocky) > 0.1, measurements);
        Assert.True(shares.Max(share => share.Forest) - shares.Min(share => share.Forest) < 1.2, measurements);
        Assert.True(shares.Max(share => share.Marsh) - shares.Min(share => share.Marsh) < 0.12, measurements);
        Assert.True(shares.Max(share => share.Badlands) - shares.Min(share => share.Badlands) < 0.9, measurements);
    }
}
