namespace ProceduralWorld.Core.World.Hydrology;

internal static class DepressionBreacher
{
    internal const float MaximumLakeDepth = 0.012f;
    internal const float MinimumLakeDepth = 0.002f;

    public static int Carve(int width, int height, float[] elevation, float seaLevel,
        DrainageMap drainage, WaterBodyMap bodies, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        float mapRelative = WorldGenerationScale.MapRelativeFactor(width, height);
        int minimumArea = Math.Max(2, (int)MathF.Ceiling(16f * mapRelative * mapRelative));
        var deepest = bodies.Lakes.Select(basin => basin.Seed).ToArray();
        for (int index = 0; index < elevation.Length; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            int id = bodies.LakeIds[index];
            if (id != 0 && elevation[index] < elevation[deepest[id - 1]]) deepest[id - 1] = index;
        }

        int breached = 0;
        foreach (var basin in bodies.Lakes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int current = deepest[basin.Id - 1];
            bool retainLake = basin.TileCount >= minimumArea && basin.MaximumDepth >= MinimumLakeDepth;
            float level = MathF.Max(seaLevel + 0.00003f,
                elevation[current] + (retainLake ? MaximumLakeDepth : 0f));
            if (level >= basin.SurfaceElevation) continue;
            bool changed = false;
            int steps = 0;
            while (current >= 0 && !bodies.Ocean[current] && drainage.SpillElevation[current] > level)
            {
                if ((steps++ & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                if (elevation[current] > level)
                {
                    elevation[current] = level;
                    changed = true;
                }
                drainage.SpillElevation[current] = level;
                current = drainage.Receivers[current];
            }
            if (changed) breached++;
        }
        return breached;
    }
}
