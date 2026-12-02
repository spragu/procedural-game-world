using System.Diagnostics;
using ProceduralWorld.Core.Noise;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.World;

internal static class WorldGeographyNames
{
    private static readonly string[] Roots =
    [
        "Alder", "Amber", "Ash", "Bell", "Briar", "Cloud", "Copper", "Crow", "Dawn", "Ember", "Fern", "Flint", "Frost",
        "Garnet", "Glass", "Hawthorn", "Heather", "Iris", "Juniper", "Larch", "Linden", "Mercury", "Mist", "Moon",
        "Moss", "Otter", "Pine", "Rain", "Reed", "Rook", "Rowan", "Sable", "Silver", "Snow", "Stone", "Sun", "Wren",
    ];
    private static readonly string[] RegionEndings =
        ["Basin", "Bluffs", "Crossing", "Downs", "Edge", "Fen", "Fields", "Heath", "Hollow", "March", "Reach", "Vale", "Weald"];
    private static readonly string[] RiverEndings = ["Beck", "Brook", "Creek", "Run", "River", "Water"];
    private static readonly string[] PeakEndings = ["Crown", "Horn", "Peak", "Pinnacle", "Spire", "Summit"];

    internal static WorldGenerationResult Apply(WorldGenerationResult world, CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        var map = world.Map;
        var used = new HashSet<string>(StringComparer.Ordinal);
        var gameplay = world.Gameplay;
        if (gameplay is not null)
        {
            var before = gameplay.Regions;
            var regions = before.Regions.Select(region => region with
            {
                Name = Name(region.Anchor, "region", RegionEndings, 0x524547494F4EUL),
            }).ToList();
            var named = new RegionMap(before.Traversal, before.Connectivity, before.PlayableAreaId, before.Labels.ToArray(), regions);
            gameplay = new GameplayWorld(named, gameplay.Entry, gameplay.Landmark, gameplay.Routes.ToArray(),
                gameplay.Crossings.ToList(), gameplay.Reservations.ToArray(), gameplay.Quality, gameplay.Landmarks.ToArray(),
                gameplay.Sites.ToArray(), gameplay.Encounters.ToArray(), gameplay.RoadNetwork,
                gameplay.Collision.IsEmpty ? null : gameplay.Collision.ToArray(), gameplay.Obstacles.ToArray());
        }
        var hydrology = world.Hydrology ?? new WorldHydrology([], [], [], [], CountOcean(map, token), 0, 0, 0, 0, 0);
        hydrology = hydrology with
        {
            RiverNames = hydrology.Headwaters.Select(source => new NamedWorldFeature(
                Name(source, "river", RiverEndings, 0x5249564552UL), source)).ToArray(),
            PeakNames = Peaks(map, token).Select(peak => new NamedWorldFeature(
                Name(peak, "peak", PeakEndings, 0x5045414BUL), peak)).ToArray(),
        };
        timer.Stop();
        const string pass = "geographic names";
        return new WorldGenerationResult(map, [.. world.Timings, new(pass, timer.ElapsedMilliseconds)],
            world.Elapsed + timer.Elapsed, world.MaxDegreeOfParallelism, gameplay, hydrology,
            [.. world.GenerationPasses ?? [], new(pass, 1)], world.TraversalRules)
        {
            GameplayConstructionTimings = world.GameplayConstructionTimings,
        };

        string Name(TilePosition location, string category, string[] endings, ulong salt)
        {
            token.ThrowIfCancellationRequested();
            var random = new SplitMix64(salt ^ (uint)map.Options.Seed ^ ((ulong)(uint)location.X << 32) ^
                ((ulong)(uint)location.Y << 16));
            int possibilities = Roots.Length * endings.Length;
            int first = (int)(random.NextUInt() % (uint)possibilities);
            for (int offset = 0; offset < possibilities; offset++)
            {
                int choice = (first + offset) % possibilities;
                string name = $"{Roots[choice / endings.Length]} {endings[choice % endings.Length]}";
                if (used.Add(name)) return name;
            }
            return FormattableString.Invariant($"{Roots[first / endings.Length]} {category} ({location.X}, {location.Y})");
        }
    }

    private static int CountOcean(WorldMap map, CancellationToken token)
    {
        int count = 0;
        for (int index = 0; index < map.TileCount; index++)
        {
            if ((index & 4095) == 0) token.ThrowIfCancellationRequested();
            if (map.Tiles[index].Biome is BiomeId.DeepOcean or BiomeId.Ocean or BiomeId.ShallowWater or BiomeId.CoralReef)
                count++;
        }
        return count;
    }

    private static List<TilePosition> Peaks(WorldMap map, CancellationToken token)
    {
        var peaks = new List<(int Index, ushort Elevation)>();
        float minimum = map.Options.SeaLevel + (1f - map.Options.SeaLevel) * .35f;
        for (int y = 1; y < map.Height - 1; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 1; x < map.Width - 1; x++)
            {
                var tile = map[x, y];
                if (tile.IsWater || tile.Elevation < minimum) continue;
                ushort height = tile.ElevationSample;
                if (map[x - 1, y].ElevationSample >= height || map[x, y - 1].ElevationSample >= height ||
                    map[x + 1, y].ElevationSample > height || map[x, y + 1].ElevationSample > height) continue;
                peaks.Add((map.Index(x, y), height));
            }
        }
        var chosen = new List<TilePosition>();
        int separation = Math.Max(8, Math.Min(map.Width, map.Height) / 10);
        int limit = Math.Clamp(map.Width / 128, 3, 12);
        foreach (var peak in peaks.OrderByDescending(peak => peak.Elevation).ThenBy(peak => peak.Index))
        {
            token.ThrowIfCancellationRequested();
            var position = new TilePosition(peak.Index % map.Width, peak.Index / map.Width);
            if (chosen.Any(other => CrossingPlanner.SquaredDistance(position, other) < (long)separation * separation)) continue;
            chosen.Add(position);
            if (chosen.Count == limit) break;
        }
        return chosen;
    }
}
