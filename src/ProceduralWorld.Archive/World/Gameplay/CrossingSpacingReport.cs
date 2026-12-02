namespace ProceduralWorld.Core.World.Gameplay;

public sealed record CrossingSpacingReport(
    int RiverTiles,
    int RiverTilesWithoutCrossing,
    float? MedianDistance,
    float? NinetiethPercentileDistance,
    float? LongestDistance)
{
    public float ShareWithoutCrossing => RiverTiles == 0 ? 0f : RiverTilesWithoutCrossing / (float)RiverTiles;

    public static CrossingSpacingReport Measure(WorldMap terrain, float tileSize, CancellationToken cancellationToken = default)
    {
        if (terrain is null) throw new ArgumentNullException(nameof(terrain));
        if (!float.IsFinite(tileSize) || tileSize <= 0f) throw new ArgumentOutOfRangeException(nameof(tileSize));

        int width = terrain.Width;
        int height = terrain.Height;
        var tiles = terrain.Tiles;
        // Zero is outside the bank corridor, -1 is unvisited, and positive values count steps plus one.
        var distances = new int[tiles.Length];
        int riverTiles = 0;
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                if (tiles[y * width + x].Biome != BiomeId.River) continue;
                riverTiles++;
                for (int row = Math.Max(0, y - 1); row <= Math.Min(height - 1, y + 1); row++)
                    for (int column = Math.Max(0, x - 1); column <= Math.Min(width - 1, x + 1); column++)
                        distances[row * width + column] = -1;
            }
        }
        if (riverTiles == 0) return new(0, 0, null, null, null);

        var frontier = new Queue<int>();
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                // A ford uses the same wadeable Stream terrain as a natural crossing.
                if (tiles[index].Biome is not (BiomeId.RiverBridge or BiomeId.Stream)) continue;
                distances[index] = 1;
                frontier.Enqueue(index);
            }
        }
        int visits = 0;
        while (frontier.TryDequeue(out int index))
        {
            if ((visits++ & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            int x = index % width;
            int y = index / width;
            for (int row = Math.Max(0, y - 1); row <= Math.Min(height - 1, y + 1); row++)
                for (int column = Math.Max(0, x - 1); column <= Math.Min(width - 1, x + 1); column++)
                {
                    int next = row * width + column;
                    if (distances[next] != -1) continue;
                    distances[next] = distances[index] + 1;
                    frontier.Enqueue(next);
                }
        }

        var sampled = new List<int>(riverTiles);
        for (int index = 0; index < tiles.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (tiles[index].Biome == BiomeId.River && distances[index] > 0) sampled.Add(distances[index] - 1);
        }
        if (sampled.Count == 0) return new(riverTiles, riverTiles, null, null, null);

        sampled.Sort();
        return new(riverTiles, riverTiles - sampled.Count, sampled[sampled.Count / 2] * tileSize,
            sampled[sampled.Count * 9 / 10] * tileSize, sampled[^1] * tileSize);
    }
}
