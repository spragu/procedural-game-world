namespace ProceduralWorld.Core.World;

internal static class LandClimateCalibration
{
    public static (byte[] Temperature, byte[] Moisture) Build(WorldGenerationOptions options, ReadOnlySpan<float> elevation,
        ReadOnlySpan<bool> lakes, ReadOnlySpan<byte> riverFlow, ReadOnlySpan<byte> temperature, ReadOnlySpan<byte> moisture,
        CancellationToken cancellationToken)
    {
        Span<int> temperatureCounts = stackalloc int[256];
        Span<int> moistureCounts = stackalloc int[256];
        temperatureCounts.Clear();
        moistureCounts.Clear();
        int land = 0;
        for (int index = 0; index < elevation.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (!IsLand(elevation[index], options.SeaLevel, lakes[index], riverFlow[index])) continue;
            temperatureCounts[temperature[index]]++;
            moistureCounts[moisture[index]]++;
            land++;
        }
        var temperatures = new byte[256];
        var moistures = new byte[256];
        if (land == 0) return (temperatures, moistures);
        Calibrate(temperatureCounts, land, options.TemperatureBias * 0.5f, temperatures);
        Calibrate(moistureCounts, land, options.MoistureBias * 0.5f, moistures);
        return (temperatures, moistures);
    }

    public static bool IsLand(float elevation, float seaLevel, bool lake, byte riverFlow) =>
        elevation >= seaLevel && !lake && riverFlow < 26;

    private static void Calibrate(ReadOnlySpan<int> counts, int total, float bias, Span<byte> values)
    {
        int first = 0, last = counts.Length - 1;
        while (counts[first] == 0) first++;
        while (counts[last] == 0) last--;
        if (first == last)
        {
            values[first] = (byte)first;
            return;
        }

        // Give tied samples the midpoint of their rank band. Anchor the
        // endpoints so even a compressed climate covers the usable range.
        double minimumRank = counts[first] * 0.5;
        double maximumRank = total - counts[last] * 0.5;
        int preceding = 0;
        for (int index = first; index <= last; index++)
        {
            if (counts[index] == 0) continue;
            double middleRank = preceding + counts[index] * 0.5;
            double percentile = (middleRank - minimumRank) / (maximumRank - minimumRank);
            // Ranking removes uniform shifts, so reapply the authored bias.
            values[index] = (byte)Math.Round(Math.Clamp(percentile + bias, 0, 1) * byte.MaxValue);
            preceding += counts[index];
        }
    }
}
