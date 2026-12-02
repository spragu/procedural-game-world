using ProceduralWorld.Core.Noise;

namespace ProceduralWorld.Core.World;

internal static class DangerBiomeAllocation
{
    public static void Apply(WorldGenerationOptions options, WorldTile[] tiles, ReadOnlySpan<byte> danger,
        CancellationToken cancellationToken)
    {
        if (options.DifficultyStrength <= 0f) return;

        Span<int> remaining = stackalloc int[256];
        remaining.Clear();
        int land = 0;
        for (int index = 0; index < tiles.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            WorldTile tile = tiles[index];
            if (tile.IsWater) continue;
            land++;
            if (IsEligible(tile)) remaining[danger[index]]++;
        }

        int blightBudget = (int)Math.Round(land * 0.04);
        int secondaryBudget = (int)Math.Round(land * 0.06);
        Span<int> blight = stackalloc int[256];
        Span<int> secondary = stackalloc int[256];
        for (int rank = remaining.Length - 1; rank >= 0; rank--)
        {
            blight[rank] = Math.Min(remaining[rank], blightBudget);
            blightBudget -= blight[rank];
            secondary[rank] = Math.Min(remaining[rank] - blight[rank], secondaryBudget);
            secondaryBudget -= secondary[rank];
        }

        var tieBreaker = new SplitMix64(WorldSeedStreams.Stream(options, "biome.danger-ties", unchecked((ulong)options.Seed + 0xDB4F0B9175AE2165UL)));
        var volcanism = new FractalNoise(WorldSeedStreams.Noise(options, "biome.volcanism", 7717), octaves: 3, frequency: 4.2f);
        int width = options.Width;
        float invWidth = 1f / width;
        float invHeight = 1f / options.Height;
        for (int index = 0; index < tiles.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            int rank = danger[index];
            if (blight[rank] + secondary[rank] == 0 || !IsEligible(tiles[index])) continue;

            int candidates = remaining[rank]--;
            int draw = blight[rank] == candidates || secondary[rank] == candidates
                ? 0
                : (int)(tieBreaker.NextUInt() % (uint)candidates);
            if (draw < blight[rank])
            {
                blight[rank]--;
                tiles[index] = tiles[index].WithBiome(BiomeId.Blightlands);
            }
            else if (draw < blight[rank] + secondary[rank])
            {
                secondary[rank]--;
                float activity = volcanism.Sample01(index % width * invWidth, index / width * invHeight);
                tiles[index] = tiles[index].WithBiome(activity >= 0.52f ? BiomeId.Volcanic : BiomeId.AshWaste);
            }
        }
    }

    private static bool IsEligible(WorldTile tile) =>
        !tile.IsWater && tile.Biome is not (BiomeId.SnowPeak or BiomeId.Glacier);
}
