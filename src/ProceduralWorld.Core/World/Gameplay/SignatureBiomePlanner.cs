using ProceduralWorld.Core.Noise;

namespace ProceduralWorld.Core.World.Gameplay;

internal static class SignatureBiomePlanner
{
    internal static void Paint(RegionMap regions, WorldTile[] tiles, GameplayReservation[] reservations,
        ulong seed, CancellationToken token)
    {
        var map = regions.Traversal.Terrain;
        int radius = Math.Clamp((int)MathF.Round(32f / map.Scale.TileSize), 3, 24);
        var candidates = new Dictionary<(ushort Region, BiomeId Signature), (TilePosition Center, uint Rank)>();
        foreach (int index in CandidateGrid.Indices(map.Width, map.Height, 120_000, token))
        {
            int x = index % map.Width, y = index / map.Width;
            var tile = tiles[index];
            ushort region = regions.RegionAt(x, y);
            if (region == 0 || Signature(tile) is not { } signature || !Matches(x, y, region, signature)) continue;
            int reach = radius / 2;
            if (!Matches(x - reach, y, region, signature) || !Matches(x + reach, y, region, signature) ||
                !Matches(x, y - reach, region, signature) || !Matches(x, y + reach, region, signature)) continue;
            var random = new SplitMix64(seed ^ (ulong)index);
            uint rank = random.NextUInt();
            if (!candidates.TryGetValue((region, signature), out var previous) || rank < previous.Rank)
                candidates[(region, signature)] = (new(x, y), rank);
        }

        foreach (var (key, candidate) in candidates.OrderBy(pair => pair.Key.Region).ThenBy(pair => pair.Key.Signature))
        {
            token.ThrowIfCancellationRequested();
            var (region, signature) = key;
            var center = candidate.Center;
            var frontier = new Queue<TilePosition>();
            Fill(center.X, center.Y);
            while (frontier.TryDequeue(out var point))
            {
                Fill(point.X - 1, point.Y);
                Fill(point.X + 1, point.Y);
                Fill(point.X, point.Y - 1);
                Fill(point.X, point.Y + 1);
            }

            void Fill(int x, int y)
            {
                var position = new TilePosition(x, y);
                if (CrossingPlanner.SquaredDistance(center, position) > radius * radius || !Matches(x, y, region, signature)) return;
                int index = map.Index(x, y);
                tiles[index] = tiles[index].WithBiome(signature);
                frontier.Enqueue(position);
            }
        }

        bool Matches(int x, int y, ushort region, BiomeId signature) => regions.RegionAt(x, y) == region &&
            reservations[map.Index(x, y)] == GameplayReservation.None && Signature(tiles[map.Index(x, y)]) == signature;
    }

    private static BiomeId? Signature(WorldTile tile) => tile.Biome switch
    {
        BiomeId.Desert when tile.Moisture < .4f => BiomeId.SaltFlats,
        BiomeId.AshWaste or BiomeId.Volcanic or BiomeId.Blightlands => BiomeId.CrystalFields,
        BiomeId.Tundra or BiomeId.BorealForest when tile.Moisture < .7f => BiomeId.PetrifiedForest,
        BiomeId.TemperateForest or BiomeId.Rainforest when tile.Moisture >= .5f => BiomeId.MushroomGrove,
        _ => null,
    };
}
