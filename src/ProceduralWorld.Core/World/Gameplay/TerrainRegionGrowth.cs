namespace ProceduralWorld.Core.World.Gameplay;

internal static class TerrainRegionGrowth
{
    private static readonly (int X, int Y)[] Neighbors = [(-1, 0), (1, 0), (0, -1), (0, 1)];

    internal static (List<int> Anchors, ushort[] Labels) Build(TraversalMap traversal, ConnectivityMap connectivity,
        int playableArea, TilePosition entry, CancellationToken cancellationToken)
    {
        var anchors = SelectAnchors(traversal, connectivity, playableArea, entry, cancellationToken);
        var terrain = traversal.Terrain;
        int width = terrain.Width;
        var boundaryCosts = TerrainBoundaryCosts(terrain, cancellationToken);
        float gradeScale = (terrain.Options.Terraces?.ElevationScale ?? 40f) / traversal.Scale.TileSize;
        var costs = new int[terrain.TileCount];
        Array.Fill(costs, int.MaxValue);
        var labels = new ushort[terrain.TileCount];
        var frontier = new PriorityQueue<int, (int Cost, int Index)>();
        for (int anchor = 0; anchor < anchors.Count; anchor++)
        {
            int index = anchors[anchor];
            labels[index] = (ushort)(anchor + 1);
            costs[index] = 0;
            frontier.Enqueue(index, (0, index));
        }

        int visited = 0;
        while (frontier.TryDequeue(out int index, out var priority))
        {
            if ((visited++ & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (priority.Cost != costs[index]) continue;
            int x = index % width;
            int y = index / width;
            var tile = terrain.Tiles[index];
            foreach (var (dx, dy) in Neighbors)
            {
                if (connectivity.AreaAt(x + dx, y + dy) != playableArea) continue;
                int next = terrain.Index(x + dx, y + dy);
                var adjacent = terrain.Tiles[next];
                int step = 16 + (tile.Biome == adjacent.Biome ? 0 : 32)
                    + Math.Max(boundaryCosts[index], boundaryCosts[next]);
                step += (int)(MathF.Min(2f, MathF.Abs(adjacent.Elevation - tile.Elevation) * gradeScale) * 18f);
                step += (int)(MathF.Abs(tile.Danger - adjacent.Danger) * 48f);
                if (DangerScale.ToTier(tile.Danger) != DangerScale.ToTier(adjacent.Danger)) step += 18;
                int cost = priority.Cost + step;
                if (cost >= costs[next]) continue;
                costs[next] = cost;
                labels[next] = labels[index];
                frontier.Enqueue(next, (cost, next));
            }
        }
        return (anchors, labels);
    }

    private static List<int> SelectAnchors(TraversalMap traversal, ConnectivityMap connectivity, int playableArea,
        TilePosition entry, CancellationToken cancellationToken)
    {
        var terrain = traversal.Terrain;
        int width = terrain.Width;
        var candidates = CandidateGrid.Indices(width, terrain.Height, 32768, cancellationToken)
            .Where(index => connectivity.AreaAt(index % width, index / width) == playableArea).ToArray();
        int bands = Enum.GetValues<DangerTier>().Length;
        var tiers = new int[candidates.Length];
        var nearest = new long[candidates.Length];
        var available = new int[bands];
        var allocated = new int[bands];
        var anchors = new List<int> { terrain.Index(entry.X, entry.Y) };
        allocated[(int)terrain[entry.X, entry.Y].Tier]++;
        for (int index = 0; index < candidates.Length; index++)
        {
            int tier = (int)terrain.Tiles[candidates[index]].Tier;
            tiers[index] = tier;
            available[tier]++;
            nearest[index] = DistanceSquared(candidates[index], anchors[0]);
        }

        // Divide the seed budget among the bands and choose the most separated seed within each one.
        long spacing = Math.Max(2, (int)(traversal.Profile.ArenaRadius / traversal.Scale.TileSize));
        var best = new int[bands];
        while (anchors.Count < traversal.Profile.RegionCount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Array.Fill(best, -1);
            for (int index = 0; index < candidates.Length; index++)
            {
                int tier = tiers[index];
                if (nearest[index] <= spacing * spacing || best[tier] >= 0 && nearest[index] <= nearest[best[tier]]) continue;
                best[tier] = index;
            }
            int selected = -1;
            double lowestScore = double.MaxValue;
            for (int tier = 0; tier < bands; tier++)
            {
                if (best[tier] < 0) continue;
                double score = allocated[tier] / Math.Sqrt(available[tier]);
                if (score >= lowestScore) continue;
                (selected, lowestScore) = (tier, score);
            }
            if (selected < 0) break;
            int anchor = candidates[best[selected]];
            anchors.Add(anchor);
            allocated[selected]++;
            for (int index = 0; index < candidates.Length; index++)
                nearest[index] = Math.Min(nearest[index], DistanceSquared(candidates[index], anchor));
        }
        return anchors;

        long DistanceSquared(int first, int second)
        {
            long dx = first % width - second % width;
            long dy = first / width - second / width;
            return dx * dx + dy * dy;
        }
    }

    private static byte[] TerrainBoundaryCosts(WorldMap terrain, CancellationToken cancellationToken)
    {
        var costs = new byte[terrain.TileCount];
        for (int y = 0; y < terrain.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < terrain.Width; x++)
            {
                var tile = terrain[x, y];
                byte penalty = (byte)(terrain.IsCliff(x, y) ? 56 : tile.Biome switch
                {
                    BiomeId.River or BiomeId.RiverBridge => 48,
                    BiomeId.Stream or BiomeId.Lake => 32,
                    _ => 0,
                });
                if (penalty == 0) continue;
                int index = terrain.Index(x, y);
                costs[index] = Math.Max(costs[index], penalty);
                foreach (var (dx, dy) in Neighbors)
                {
                    if (!terrain.InBounds(x + dx, y + dy)) continue;
                    int neighbor = terrain.Index(x + dx, y + dy);
                    costs[neighbor] = Math.Max(costs[neighbor], (byte)(penalty / 2));
                }
            }
        }
        return costs;
    }
}
