using ProceduralWorld.Core.Noise;

namespace ProceduralWorld.Core.World.Gameplay;

internal static class BiomeProvincePlanner
{
    internal static RegionMap Apply(RegionMap regions, WorldTile[] tiles, GameplayReservation[] reservations,
        ulong seed, CancellationToken token)
    {
        var terrain = regions.Traversal.Terrain;
        var options = terrain.Options;
        float tileSize = terrain.Scale.TileSize;
        float relative = WorldGenerationScale.MapRelativeFactor(terrain.Width, terrain.Height);
        float[] warming = new float[regions.Regions.Count + 1];
        float[] moisture = new float[warming.Length];
        foreach (var region in regions.Regions)
        {
            var random = new SplitMix64(seed ^ (ulong)terrain.Index(region.Anchor.X, region.Anchor.Y));
            warming[region.Id] = (random.NextUInt() % 301 - 150f) / 1000;
            moisture[region.Id] = (random.NextUInt() % 401 - 200f) / 1000;
        }
        for (int y = 0; y < terrain.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < terrain.Width; x++)
            {
                int index = terrain.Index(x, y);
                ushort region = regions.RegionAt(x, y);
                var tile = tiles[index];
                if (region == 0 || reservations[index] != GameplayReservation.None || !Lowland(tile.Biome)) continue;
                float temperature = Math.Clamp(tile.Temperature + warming[region], 0, 1);
                float humidity = Math.Clamp(tile.Moisture + moisture[region], 0, 1);
                var jitter = new SplitMix64(seed ^ (ulong)index);
                float threshold = (jitter.NextUInt() % 513 - 256f) / 256;
                var climate = new ClimateSample(tile.Elevation, temperature, humidity, tile.ShoreDistance, tile.Slope,
                    0, false, 0, threshold, tile.Danger, 0);
                var biome = BiomeClassifier.Classify(climate, options, relative, tileSize, temperature, applyDangerOverride: false);
                tiles[index] = tile.WithClimate(Lowland(biome) ? biome : tile.Biome, temperature, humidity);
            }
        }
        var enclaves = PlaceEnclaves();
        var records = regions.Regions.Select(region => region with
        {
            Province = new BiomeProvince(warming[region.Id], moisture[region.Id], enclaves[region.Id].AsReadOnly()),
        }).ToList();
        return new RegionMap(regions.Traversal, regions.Connectivity, regions.PlayableAreaId, regions.Labels.ToArray(), records);

        List<BiomeEnclave>[] PlaceEnclaves()
        {
            int radius = Math.Clamp((int)MathF.Round(12f / tileSize), 2, 12);
            var candidates = new Dictionary<(ushort Region, BiomeEnclaveKind Kind), (TilePosition Position, uint Rank)>();
            foreach (int index in CandidateGrid.Indices(terrain.Width, terrain.Height, 65_536, token))
            {
                int x = index % terrain.Width, y = index / terrain.Width;
                ushort region = regions.RegionAt(x, y);
                if (region == 0 || Family(tiles[index].Biome) is not { } kind ||
                    !Fits(x, y, region, kind, radius)) continue;
                var random = new SplitMix64(seed ^ ((ulong)index << 19) ^ (ulong)kind);
                uint rank = random.NextUInt();
                if (!candidates.TryGetValue((region, kind), out var previous) || rank < previous.Rank)
                    candidates[(region, kind)] = (new(x, y), rank);
            }

            var result = Enumerable.Range(0, warming.Length).Select(_ => new List<BiomeEnclave>()).ToArray();
            foreach (var (key, candidate) in candidates.OrderBy(pair => pair.Key.Region).ThenBy(pair => pair.Key.Kind))
            {
                token.ThrowIfCancellationRequested();
                var (region, kind) = key;
                var center = candidate.Position;
                int changed = 0;
                var footprint = new Queue<TilePosition>();
                Paint(center.X, center.Y);
                while (footprint.TryDequeue(out var tile))
                {
                    Paint(tile.X - 1, tile.Y);
                    Paint(tile.X + 1, tile.Y);
                    Paint(tile.X, tile.Y - 1);
                    Paint(tile.X, tile.Y + 1);
                }
                if (changed > 0) result[region].Add(new BiomeEnclave(kind, center, radius * tileSize, changed));

                void Paint(int x, int y)
                {
                    int dx = x - center.X, dy = y - center.Y;
                    int squaredDistance = dx * dx + dy * dy;
                    if (squaredDistance > radius * radius || !Matches(x, y, region, kind)) return;
                    int index = terrain.Index(x, y);
                    var old = tiles[index];
                    float strength = 1f - .55f * squaredDistance / (radius * radius);
                    tiles[index] = kind switch
                    {
                        BiomeEnclaveKind.Oasis => old.WithClimate(BiomeId.Grassland, old.Temperature - .08f * strength,
                            old.Moisture + .6f * strength),
                        BiomeEnclaveKind.Glade => old.WithClimate(BiomeId.Grassland, old.Temperature + .06f * strength,
                            old.Moisture - .24f * strength),
                        _ => old.WithClimate(BiomeId.Marsh, old.Temperature + .35f * strength, old.Moisture + .35f * strength),
                    };
                    footprint.Enqueue(new(x, y));
                    changed++;
                }
            }
            return result;
        }

        bool Fits(int x, int y, ushort region, BiomeEnclaveKind kind, int radius)
        {
            if (!Matches(x, y, region, kind)) return false;
            for (int distance = 1; distance <= radius; distance++)
                if (!Matches(x - distance, y, region, kind) || !Matches(x + distance, y, region, kind) ||
                    !Matches(x, y - distance, region, kind) || !Matches(x, y + distance, region, kind))
                    return false;
            return true;
        }

        bool Matches(int x, int y, ushort region, BiomeEnclaveKind kind) => regions.RegionAt(x, y) == region &&
            reservations[terrain.Index(x, y)] == GameplayReservation.None && Family(tiles[terrain.Index(x, y)].Biome) == kind;
    }

    private static BiomeEnclaveKind? Family(BiomeId biome) => biome switch
    {
        BiomeId.Desert => BiomeEnclaveKind.Oasis,
        BiomeId.TemperateForest or BiomeId.Rainforest or BiomeId.BorealForest => BiomeEnclaveKind.Glade,
        BiomeId.Tundra => BiomeEnclaveKind.HotSpring,
        _ => null,
    };

    private static bool Lowland(BiomeId biome) =>
        biome is BiomeId.Grassland or BiomeId.Savanna or BiomeId.Shrubland or BiomeId.Desert or BiomeId.Marsh
            or BiomeId.TemperateForest or BiomeId.Rainforest or BiomeId.BorealForest or BiomeId.Tundra;
}
