// Read-only measurement probe for the procedural world review.
// It references ProceduralWorld.Core and reads the shipped Elderglen archive; it never writes into either repository.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

const string ElderglenArchive = @"C:\Users\spagu\dev\BulletHell\BulletHellGame\BulletHellGame\GameData\Worlds\elderglen-expanse.pworld";

string command = args.Length > 0 ? args[0] : "help";
switch (command)
{
    case "resdep": ResolutionDependence(args.Skip(1).Select(int.Parse).ToArray()); break;
    case "determinism": Determinism(); break;
    case "open": Openness(); break;
    case "compress": Compression(); break;
    case "newline": Newlines(args[1]); break;
    case "repro": Reproducibility(args[1]); break;
    case "biomes": BiomeReachability(int.Parse(args[1])); break;
    case "readerfuzz": ReaderRobustness(); break;
    case "perf": BuildingBlocks(); break;
    case "content": ContentVariety(); break;
    case "blight": BlightThreshold(); break;
    case "scale": ChosenScale(); break;
    case "scalesweep": ScaleSweep(int.Parse(args[1]), args.Skip(2).Select(int.Parse).ToArray()); break;
    case "rivers": RiverWidths(); break;
    case "scalequality": ScaleQuality(int.Parse(args[1])); break;
    case "densityquality": DensityScaleQuality(); break;
    case "elderglenwater": ElderglenWater(); break;
    case "glacier": GlacierPrevalence(); break;
    case "followups": Followups(); break;
    case "landings": Landings(); break;
    case "exportworld": ExportWorlds(args[1], int.Parse(args[2]), float.Parse(args[3]), args.Skip(4).Select(int.Parse).ToArray()); break;
    case "obstacles": Obstacles(); break;
    default:
        Console.WriteLine("resdep <sizes...> | determinism | open | compress | newline <outDir> | repro <outDir> | biomes <seeds> | readerfuzz | perf | content | blight | scale | scalesweep <seeds> [raster sizes...] | rivers | scalequality <seeds> | densityquality | elderglenwater | glacier | followups | obstacles");
        break;
}

// ---------------------------------------------------------------------------------------------------------------
// E17: two checks behind the second round of decisions.
static void Followups()
{
    const double ScreenArea = 74.7 * 42.0;

    // (a) Where can Elderglen's rivers be crossed once rivers block? Count separate bridges and wadeable stream reaches.
    var package = WorldArchiveReader.ReadFromFile(ElderglenArchive);
    var map = package.Map;
    int width = map.Width, height = map.Height;
    var tiles = map.Tiles.ToArray();
    float tileSize = package.Manifest.Dimensions.TileSize;
    int Components(Func<BiomeId, bool> match, int minimumTiles, out long total)
    {
        var seen = new bool[tiles.Length];
        var frontier = new Queue<int>();
        int components = 0;
        total = 0;
        for (int seed = 0; seed < tiles.Length; seed++)
        {
            if (seen[seed] || !match(tiles[seed].Biome)) continue;
            int size = 0;
            seen[seed] = true;
            frontier.Enqueue(seed);
            while (frontier.TryDequeue(out int current))
            {
                size++;
                int x = current % width, y = current / width;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if ((uint)nx >= (uint)width || (uint)ny >= (uint)height) continue;
                        int next = ny * width + nx;
                        if (seen[next] || !match(tiles[next].Biome)) continue;
                        seen[next] = true;
                        frontier.Enqueue(next);
                    }
            }
            total += size;
            if (size >= minimumTiles) components++;
        }
        return components;
    }
    int bridges = Components(biome => biome == BiomeId.RiverBridge, 4, out long bridgeTiles);
    int rivers = Components(biome => biome is BiomeId.River or BiomeId.RiverBridge, 50, out long riverTiles);
    int streams = Components(biome => biome == BiomeId.Stream, 4, out long streamTiles);
    Console.WriteLine($"Elderglen: {bridges} separate bridges ({bridgeTiles} tiles) over {rivers} river systems ({riverTiles} tiles); {streams} wadeable stream reaches ({streamTiles} tiles)");

    // Longest walk along a river bank to the nearest bridge or stream: distance from each river tile to the nearest crossing tile.
    var crossing = new bool[tiles.Length];
    for (int index = 0; index < tiles.Length; index++) crossing[index] = tiles[index].Biome is BiomeId.RiverBridge or BiomeId.Stream;
    var distance = new int[tiles.Length];
    Array.Fill(distance, int.MaxValue);
    var queue = new Queue<int>();
    for (int index = 0; index < tiles.Length; index++)
        if (crossing[index]) { distance[index] = 0; queue.Enqueue(index); }
    while (queue.TryDequeue(out int current))
    {
        int x = current % width, y = current / width;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if ((uint)nx >= (uint)width || (uint)ny >= (uint)height) continue;
                int next = ny * width + nx;
                // Walk along the river and its banks: river tiles and their immediate land neighbours.
                if (distance[next] != int.MaxValue) continue;
                bool nearRiver = tiles[next].Biome == BiomeId.River;
                if (!nearRiver)
                    for (int by = -1; by <= 1 && !nearRiver; by++)
                        for (int bx = -1; bx <= 1; bx++)
                        {
                            int px = nx + bx, py = ny + by;
                            if ((uint)px < (uint)width && (uint)py < (uint)height && tiles[py * width + px].Biome == BiomeId.River) { nearRiver = true; break; }
                        }
                if (!nearRiver) continue;
                distance[next] = distance[current] + 1;
                queue.Enqueue(next);
            }
    }
    var toCrossing = new List<float>();
    long unreachedRiver = 0;
    for (int index = 0; index < tiles.Length; index++)
    {
        if (tiles[index].Biome != BiomeId.River) continue;
        if (distance[index] == int.MaxValue) unreachedRiver++;
        else toCrossing.Add(distance[index] * tileSize);
    }
    toCrossing.Sort();
    if (toCrossing.Count > 0)
        Console.WriteLine($"  along-bank distance from a river tile to the nearest bridge or stream, world units: median {toCrossing[toCrossing.Count / 2]:0}, p90 {toCrossing[toCrossing.Count * 9 / 10]:0}, max {toCrossing[^1]:0}; " +
            $"river tiles on a system with no bridge or stream: {100.0 * unreachedRiver / Math.Max(1, unreachedRiver + toCrossing.Count):0.0}%");

    // (b) How close do today's largest settings get to the chosen density at the decided scale?
    Console.WriteLine("Decided scale (2048x2048 tiles, 4096 units), continent seed 8128, by profile:");
    foreach (var (regions, slots, spacing) in new[] { (12, 3, 48f), (64, 3, 48f), (64, 6, 48f), (64, 6, 24f) })
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
            {
                Seed = 8128, Width = 2048, Height = 2048,
                Gameplay = new GameplayProfile { WorldExtent = 4096f, RegionCount = regions, SitesPerRegion = slots, MinimumSiteSpacing = spacing },
            });
            var quality = result.Gameplay!.Quality;
            double screens = quality.PlayableTiles * 4.0 / ScreenArea;
            Console.WriteLine($"  regions {regions}, slots {slots}, spacing {spacing}: {quality.RegionCount} regions, {quality.OptionalSites} sites " +
                $"({quality.PublicEventSites} events, {quality.DungeonEntrances} dungeon anchors), {quality.EncounterLocations} encounters; " +
                $"{screens / Math.Max(1, quality.OptionalSites):0.0} screens per site, {screens / quality.RegionCount:0} screens per region; {clock.ElapsedMilliseconds} ms");
        }
        catch (Exception exception) when (exception is GameplayGenerationException or ArgumentException)
        {
            Console.WriteLine($"  regions {regions}, slots {slots}, spacing {spacing}: failed - {exception.Message.Split('.')[0]}");
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E19: export generated continents so the game's own loaders (registry reader, fixed-outworld reader, parcel
// preparation) can be tried on them. Output goes to the given scratch directory, never into a repository.
static void ExportWorlds(string outputDirectory, int size, float extent, int[] seeds)
{
    Directory.CreateDirectory(outputDirectory);
    Console.WriteLine($"Continent, default profile, {size}x{size} tiles over {extent:0} units ({extent / size:0.##} units per tile):");
    foreach (int seed in seeds)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
            {
                Seed = seed, Width = size, Height = size,
                Gameplay = new GameplayProfile { WorldExtent = extent },
            });
            string path = Path.Combine(outputDirectory, $"world-{size}-{extent:0}-{seed}.pworld");
            WorldArchiveWriter.WriteToFile(result, path);
            var quality = result.Gameplay!.Quality;
            Console.WriteLine($"  seed {seed}: {Path.GetFileName(path)}, {new FileInfo(path).Length:N0} bytes; {result.Gameplay.Landings.Count} landings, {quality.OptionalSites} sites, " +
                $"{quality.EncounterLocations} encounters; {clock.ElapsedMilliseconds} ms");
        }
        catch (Exception exception) when (exception is GameplayGenerationException or ArgumentException)
        {
            Console.WriteLine($"  seed {seed}: rejected - {exception.Message.Split('.')[0]}");
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E18: once deep water blocks, do Elderglen's entry and landings still pass the game's clear-landing check, and how
// many land tiles sit against blocking water?
static void Landings()
{
    var package = WorldArchiveReader.ReadFromFile(ElderglenArchive);
    var map = package.Map;
    var gameplay = package.Gameplay!;
    int width = map.Width, height = map.Height;
    var tiles = map.Tiles.ToArray();
    float tileSize = package.Manifest.Dimensions.TileSize;
    bool Blocks(int x, int y) => (uint)x < (uint)width && (uint)y < (uint)height
        && tiles[y * width + x].Biome is BiomeId.DeepOcean or BiomeId.Ocean or BiomeId.Lake or BiomeId.River;

    var points = new List<(string Name, TilePosition Position)> { ("entry", gameplay.Entry) };
    for (int index = 0; index < gameplay.Landings.Count; index++) points.Add(($"landing {index + 1}", gameplay.Landings[index].Center));
    foreach (var (name, position) in points)
    {
        int nearest = -1;
        BiomeId nearestBiome = default;
        for (int ring = 0; ring <= 512 && nearest < 0; ring++)
            for (int dy = -ring; dy <= ring && nearest < 0; dy++)
                for (int dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring || !Blocks(position.X + dx, position.Y + dy)) continue;
                    nearest = ring;
                    nearestBiome = tiles[(position.Y + dy) * width + position.X + dx].Biome;
                    break;
                }
        // The game's landing check (FixedOutworldDefinition.LoadTerrain): a square body of half-size 0.45 at the tile centre.
        float centreX = (position.X + 0.5f) * tileSize, centreY = (position.Y + 0.5f) * tileSize;
        bool overlaps = false;
        for (int ty = (int)Math.Floor((centreY - 0.45f) / tileSize); ty <= (int)Math.Floor((centreY + 0.45f) / tileSize); ty++)
            for (int tx = (int)Math.Floor((centreX - 0.45f) / tileSize); tx <= (int)Math.Floor((centreX + 0.45f) / tileSize); tx++)
                overlaps |= Blocks(tx, ty);
        Console.WriteLine($"  {name} at ({position.X}, {position.Y}) on {tiles[position.Y * width + position.X].Biome}: nearest blocking water {nearest} tiles = {nearest * tileSize:0.0} units ({nearestBiome}); " +
            $"0.45 body overlaps blocking water: {overlaps}");
    }

    long land = 0, shore = 0;
    for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            if (Biomes.Get(tiles[y * width + x].Biome).IsWater) continue;
            land++;
            bool near = false;
            for (int dy = -1; dy <= 1 && !near; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (Blocks(x + dx, y + dy)) { near = true; break; }
            if (near) shore++;
        }
    Console.WriteLine($"  land tiles {land}; land tiles whose 3x3 neighbourhood holds blocking water (a 0.35 body at the tile centre would touch it): {shore} = {100.0 * shore / land:0.00}%");
}

// ---------------------------------------------------------------------------------------------------------------
// E15: what would the decided water rule do to the shipped Elderglen map if it applied there too?
static void ElderglenWater()
{
    const double ScreenArea = 74.7 * 42.0;
    var package = WorldArchiveReader.ReadFromFile(ElderglenArchive);
    var map = package.Map;
    var gameplay = package.Gameplay!;
    float tileSize = package.Manifest.Dimensions.TileSize;
    int width = map.Width, height = map.Height, count = width * height;
    var tiles = map.Tiles.ToArray();
    double tileArea = tileSize * tileSize;

    var isLand = new bool[count];
    long land = 0, shallow = 0, glacier = 0, bridge = 0;
    for (int index = 0; index < count; index++)
    {
        var biome = tiles[index].Biome;
        isLand[index] = !Biomes.Get(biome).IsWater;
        if (isLand[index]) land++;
        if (biome is BiomeId.ShallowWater or BiomeId.CoralReef) shallow++;
        if (biome == BiomeId.Glacier) glacier++;
        if (biome == BiomeId.RiverBridge) bridge++;
    }
    Console.WriteLine($"Elderglen: land {land} tiles = {land * tileArea / ScreenArea:0} screens; shallow water and reef {shallow} tiles; glacier {glacier}; bridge tiles {bridge}; crossings {gameplay.Crossings.Count}");

    var rules = new (string Name, Func<BiomeId, bool> Blocks)[]
    {
        ("decided rule: deep ocean, ocean, lake, river block", biome => biome is BiomeId.DeepOcean or BiomeId.Ocean or BiomeId.Lake or BiomeId.River),
        ("generator rule at export: all water but streams blocks", biome => !Biomes.Get(biome).IsPassable),
    };
    var anchors = new List<(string Kind, TilePosition Position)>();
    foreach (var landing in gameplay.Landings) anchors.Add(("landing", landing.Center));
    foreach (var landmark in gameplay.Landmarks) anchors.Add(("landmark", landmark.Center));
    foreach (var site in gameplay.Sites) anchors.Add(("site", site.Center));
    foreach (var encounter in gameplay.Encounters) anchors.Add(("encounter", encounter.Center));
    foreach (var pad in new[] { new TilePosition(1112, 890), new TilePosition(1231, 494), new TilePosition(1363, 473) }) anchors.Add(("landmark pad", pad));

    foreach (var rule in rules)
        foreach (float radius in new[] { 0f, 0.35f })
        {
            var blocked = new bool[count];
            for (int index = 0; index < count; index++) blocked[index] = rule.Blocks(tiles[index].Biome);
            var clearance = ChebyshevDistance(blocked, width, height);
            bool Fits(int index) => radius <= 0f ? !blocked[index] : Math.Max(0f, clearance[index] - 0.5f) * tileSize >= radius;

            var reached = new bool[count];
            var frontier = new Queue<int>();
            int start = gameplay.Entry.Y * width + gameplay.Entry.X;
            reached[start] = true;
            frontier.Enqueue(start);
            while (frontier.TryDequeue(out int current))
            {
                int x = current % width, y = current / width;
                if (x > 0) Visit(current - 1);
                if (x + 1 < width) Visit(current + 1);
                if (y > 0) Visit(current - width);
                if (y + 1 < height) Visit(current + width);
            }
            void Visit(int index)
            {
                if (reached[index] || !Fits(index)) return;
                reached[index] = true;
                frontier.Enqueue(index);
            }

            // Land a player could stand on under this rule but cannot walk to from the entry.
            var label = new bool[count];
            var islands = new List<long>();
            long cutOff = 0, standable = 0;
            for (int seed = 0; seed < count; seed++)
            {
                if (!isLand[seed] || !Fits(seed)) continue;
                standable++;
                if (reached[seed] || label[seed]) continue;
                long size = 0;
                label[seed] = true;
                frontier.Enqueue(seed);
                while (frontier.TryDequeue(out int current))
                {
                    size++;
                    int x = current % width, y = current / width;
                    if (x > 0) Grow(current - 1);
                    if (x + 1 < width) Grow(current + 1);
                    if (y > 0) Grow(current - width);
                    if (y + 1 < height) Grow(current + width);
                }
                void Grow(int index)
                {
                    if (label[index] || reached[index] || !isLand[index] || !Fits(index)) return;
                    label[index] = true;
                    frontier.Enqueue(index);
                }
                cutOff += size;
                islands.Add(size);
            }
            islands.Sort((first, second) => second.CompareTo(first));
            var sizeable = islands.Where(size => size * tileArea >= 100).ToList();
            Console.WriteLine($"{rule.Name}; actor radius {radius}:");
            Console.WriteLine($"    standable land {standable} tiles; cut off from the entry {cutOff} tiles = {cutOff * tileArea:0} sq units = {cutOff * tileArea / ScreenArea:0.0} screens " +
                $"({100.0 * cutOff / Math.Max(1, standable):0.00}% of standable land)");
            Console.WriteLine($"    cut-off pieces: {islands.Count} in total, {sizeable.Count} of at least 100 sq units; largest {string.Join(", ", islands.Take(6).Select(size => (size * tileArea).ToString("0")))} sq units");
            var missed = new List<string>();
            foreach (var group in anchors.GroupBy(anchor => anchor.Kind))
            {
                int ok = 0, total = 0;
                foreach (var anchor in group)
                {
                    total++;
                    bool near = false;
                    for (int dy = -4; dy <= 4 && !near; dy++)
                        for (int dx = -4; dx <= 4; dx++)
                        {
                            int x = anchor.Position.X + dx, y = anchor.Position.Y + dy;
                            if ((uint)x < (uint)width && (uint)y < (uint)height && reached[y * width + x]) { near = true; break; }
                        }
                    if (near) ok++;
                }
                missed.Add($"{group.Key} {ok}/{total}");
            }
            Console.WriteLine($"    reachable from the entry (within 2 units): {string.Join(", ", missed)}");
        }

    static ushort[] ChebyshevDistance(bool[] blocked, int width, int height)
    {
        var distance = new ushort[blocked.Length];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                if (blocked[index]) continue;
                int best = Math.Min(Math.Min(x + 1, width - x), Math.Min(y + 1, height - y));
                if (x > 0) best = Math.Min(best, distance[index - 1] + 1);
                if (y > 0)
                {
                    best = Math.Min(best, distance[index - width] + 1);
                    if (x > 0) best = Math.Min(best, distance[index - width - 1] + 1);
                    if (x + 1 < width) best = Math.Min(best, distance[index - width + 1] + 1);
                }
                distance[index] = (ushort)Math.Min(best, ushort.MaxValue - 1);
            }
        for (int y = height - 1; y >= 0; y--)
            for (int x = width - 1; x >= 0; x--)
            {
                int index = y * width + x;
                int best = distance[index];
                if (best == 0) continue;
                if (x + 1 < width) best = Math.Min(best, distance[index + 1] + 1);
                if (y + 1 < height)
                {
                    best = Math.Min(best, distance[index + width] + 1);
                    if (x > 0) best = Math.Min(best, distance[index + width - 1] + 1);
                    if (x + 1 < width) best = Math.Min(best, distance[index + width + 1] + 1);
                }
                distance[index] = (ushort)best;
            }
        return distance;
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E16: how much glacier appears once the climate is cold enough, and where?
static void GlacierPrevalence()
{
    Console.WriteLine("Continent, 512x512, seeds 0..9. Glacier is one biome id used for land ice, frozen rivers and ice over cold sea.");
    foreach (float bias in new[] { 0f, -0.3f, -0.6f, -1f })
    {
        double landShare = 0, mapShare = 0, overSea = 0, frozenRiver = 0, landIce = 0;
        int accepted = 0;
        var reasons = new Dictionary<string, int>();
        const int seeds = 10;
        for (int seed = 0; seed < seeds; seed++)
        {
            var options = new WorldGenerationOptions { Seed = seed, Width = 512, Height = 512, TemperatureBias = bias };
            var map = WorldGenerator.Generate(options);
            long dryLand = 0, glacier = 0, sea = 0, river = 0, ice = 0;
            foreach (var tile in map.Tiles)
            {
                if (tile.Biome == BiomeId.Glacier)
                {
                    glacier++;
                    if (tile.Elevation < options.SeaLevel) sea++;
                    else if (tile.RiverFlow > 0.5f) river++;
                    else ice++;
                }
                if (!tile.IsWater && tile.Elevation >= options.SeaLevel) dryLand++;
            }
            landShare += 100.0 * (river + ice) / Math.Max(1, dryLand) / seeds;
            mapShare += 100.0 * glacier / map.TileCount / seeds;
            overSea += 100.0 * sea / Math.Max(1, glacier) / seeds;
            frozenRiver += 100.0 * river / Math.Max(1, glacier) / seeds;
            landIce += 100.0 * ice / Math.Max(1, glacier) / seeds;
            try
            {
                WorldGenerator.GenerateDetailed(options with { Gameplay = new GameplayProfile() });
                accepted++;
            }
            catch (GameplayGenerationException exception)
            {
                string reason = exception.Message.Split('.')[0];
                reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
            }
        }
        Console.WriteLine($"  temperature bias {bias,5:0.0}: glacier {mapShare:0.00}% of map, {landShare:0.00}% of land above sea level; of glacier tiles: over sea {overSea:0}%, frozen river {frozenRiver:0}%, land ice {landIce:0}%; " +
            $"playable layout accepted {accepted}/{seeds}" + (reasons.Count == 0 ? "" : " (" + string.Join("; ", reasons.Select(pair => $"{pair.Value}x {pair.Key}")) + ")"));
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E14: what do accepted worlds look like at 2 units per tile, by world size?
static void ScaleQuality(int seedCount)
{
    const double ScreenArea = 74.7 * 42.0;
    Console.WriteLine($"Continent, default profile and options, seeds 0..{seedCount - 1}, 2 units per tile. Medians (min..max) over accepted worlds.");
    foreach (int size in new[] { 512, 1024, 2048 })
    {
        var screens = new List<double>();
        var route = new List<double>();
        var sites = new List<double>();
        var perSite = new List<double>();
        var slowest = new List<double>();
        var roadShare = new List<double>();
        var regionScreens = new List<double>();
        var seconds = new List<double>();
        for (int seed = 0; seed < seedCount; seed++)
        {
            try
            {
                var clock = Stopwatch.StartNew();
                var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
                {
                    Seed = seed, Width = size, Height = size, Gameplay = new GameplayProfile { WorldExtent = size * 2f },
                });
                seconds.Add(clock.Elapsed.TotalSeconds);
                var gameplay = result.Gameplay!;
                var quality = gameplay.Quality;
                double area = quality.PlayableTiles * 4.0 / ScreenArea;
                screens.Add(area);
                route.Add(quality.MainRouteLength);
                sites.Add(quality.OptionalSites);
                perSite.Add(area / Math.Max(1, quality.OptionalSites));
                slowest.Add(gameplay.Landings.Max(landing => landing.TravelSecondsToCore));
                regionScreens.Add(area / Math.Max(1, quality.RegionCount));
                long land = 0, road = 0;
                foreach (var tile in result.Map.Tiles)
                {
                    if (tile.IsWater) continue;
                    land++;
                    if (tile.Biome is BiomeId.AncientRoad or BiomeId.RiverBridge) road++;
                }
                roadShare.Add(100.0 * road / land);
            }
            catch (GameplayGenerationException)
            {
            }
        }
        string Stat(List<double> values, string format)
        {
            if (values.Count == 0) return "n/a";
            var sorted = values.Order().ToArray();
            return $"{sorted[sorted.Length / 2].ToString(format)} ({sorted[0].ToString(format)}..{sorted[^1].ToString(format)})";
        }
        Console.WriteLine($"  {size}x{size} tiles = {size * 2} units: accepted {screens.Count}/{seedCount}; generation {Stat(seconds, "0.0")} s");
        Console.WriteLine($"      playable screens {Stat(screens, "0")}; main route {Stat(route, "0")} units; slowest landing to core {Stat(slowest, "0")} s at speed 6");
        Console.WriteLine($"      sites {Stat(sites, "0")}; screens per site {Stat(perSite, "0.0")}; screens per region {Stat(regionScreens, "0")}; road share of land {Stat(roadShare, "0.0")}%");
    }
}

// ---------------------------------------------------------------------------------------------------------------
// P4-7: compare the phased density profile at the three physical extents and report every refusal.
static void DensityScaleQuality()
{
    const double ScreenArea = 74.7 * 42;
    var groups = new (ContinentShape Shape, int Extent, int Count)[]
    {
        (ContinentShape.Continent, 1024, 20), (ContinentShape.Continent, 2048, 20), (ContinentShape.Continent, 4096, 20),
        (ContinentShape.Island, 4096, 4), (ContinentShape.Archipelago, 4096, 4),
    };
    foreach (var group in groups)
    {
        var summaries = new (double[]? Measurements, string? Error)[group.Count];
        Parallel.For(0, group.Count, new ParallelOptions { MaxDegreeOfParallelism = 2 }, seed =>
        {
            try
            {
                var generated = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
                {
                    Seed = seed, Shape = group.Shape, Size = new(group.Extent, group.Extent, 2),
                    Gameplay = new() { ContentDensity = new() { SiteDensityVariation = .85 } },
                }, new WorldGenerationExecutionOptions { MaxDegreeOfParallelism = 8 });
                var gameplay = generated.Gameplay!;
                var quality = gameplay.Quality;
                double screens = quality.PlayableTiles * 4d / ScreenArea;
                summaries[seed].Measurements = [screens, quality.MainRouteLength,
                    gameplay.Landings.Max(landing => landing.TravelSecondsToCore), quality.OptionalSites,
                    screens / Math.Max(1, quality.OptionalSites), MedianRiverRun(generated.Map), quality.RegionCount];
            }
            catch (GameplayGenerationException exception)
            {
                summaries[seed].Error = exception.Message;
            }
        });
        for (int seed = 0; seed < summaries.Length; seed++)
            if (summaries[seed].Error is { } error) Console.WriteLine($"{group.Shape} {group.Extent} seed {seed} rejected. {error}");
        var accepted = summaries.Where(summary => summary.Measurements is not null).Select(summary => summary.Measurements!).ToArray();
        Console.WriteLine($"{group.Shape} {group.Extent} units: accepted {accepted.Length}/{group.Count}");
        if (accepted.Length == 0) continue;
        double[] medians = Enumerable.Range(0, 7).Select(column =>
        {
            var ordered = accepted.Select(sample => sample[column]).Order().ToArray();
            return (ordered[(ordered.Length - 1) / 2] + ordered[ordered.Length / 2]) / 2;
        }).ToArray();
        Console.WriteLine($"  Median {medians[0]:F0} playable screens, {medians[1]:F0} unit main route, {medians[2]:F0} s slowest landing, " +
            $"{medians[3]:F1} sites, {medians[4]:F1} screens per site, {medians[5]:F1} unit river run, {medians[6]:F0} regions.");
    }

    static double MedianRiverRun(WorldMap map)
    {
        var runs = new List<int>();
        for (int y = 0; y < map.Height; y += 4)
        {
            int run = 0;
            for (int x = 0; x < map.Width; x++)
            {
                if (map[x, y].Biome is BiomeId.River or BiomeId.RiverBridge) { run++; continue; }
                if (run > 0) runs.Add(run);
                run = 0;
            }
            if (run > 0) runs.Add(run);
        }
        if (runs.Count == 0) return 0;
        runs.Sort();
        return (runs[(runs.Count - 1) / 2] + runs[runs.Count / 2]) * map.Scale.TileSize / 2;
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E13: how wide are the rivers of the shipped world, in tiles and in world units?
static void RiverWidths()
{
    var package = WorldArchiveReader.ReadFromFile(ElderglenArchive);
    var map = package.Map;
    float tileSize = package.Manifest.Dimensions.TileSize;
    int width = map.Width, height = map.Height;
    var tiles = map.Tiles.ToArray();
    bool Blocks(int x, int y) => tiles[y * width + x].Biome is BiomeId.River or BiomeId.RiverBridge;

    // Width of a channel at a tile = the shorter of its east-west and north-south runs through that tile.
    var horizontal = new ushort[tiles.Length];
    var vertical = new ushort[tiles.Length];
    for (int y = 0; y < height; y++)
    {
        int start = -1;
        for (int x = 0; x <= width; x++)
        {
            bool river = x < width && Blocks(x, y);
            if (river && start < 0) start = x;
            if (!river && start >= 0)
            {
                for (int fill = start; fill < x; fill++) horizontal[y * width + fill] = (ushort)(x - start);
                start = -1;
            }
        }
    }
    for (int x = 0; x < width; x++)
    {
        int start = -1;
        for (int y = 0; y <= height; y++)
        {
            bool river = y < height && Blocks(x, y);
            if (river && start < 0) start = y;
            if (!river && start >= 0)
            {
                for (int fill = start; fill < y; fill++) vertical[fill * width + x] = (ushort)(y - start);
                start = -1;
            }
        }
    }
    var widths = new List<int>();
    long riverTiles = 0, streamTiles = 0;
    for (int index = 0; index < tiles.Length; index++)
    {
        if (tiles[index].Biome == BiomeId.Stream) streamTiles++;
        if (horizontal[index] == 0) continue;
        riverTiles++;
        widths.Add(Math.Min(horizontal[index], vertical[index]));
    }
    widths.Sort();
    int At(double q) => widths[(int)Math.Min(widths.Count - 1, widths.Count * q)];
    Console.WriteLine($"Elderglen: {riverTiles} river tiles, {streamTiles} stream tiles, tile {tileSize} units");
    Console.WriteLine($"  channel width (shorter axis run through each river tile), tiles: p10 {At(.1)}, median {At(.5)}, p90 {At(.9)}, max {At(1)}");
    Console.WriteLine($"  the same in world units at {tileSize} units per tile: p10 {At(.1) * tileSize}, median {At(.5) * tileSize}, p90 {At(.9) * tileSize}, max {At(1) * tileSize}");
    Console.WriteLine($"  the same raster at 2 units per tile: p10 {At(.1) * 2}, median {At(.5) * 2}, p90 {At(.9) * 2}, max {At(1) * 2}");
    Console.WriteLine($"  crossings in the shipped world: {string.Join(", ", package.Gameplay!.Crossings.Select(crossing => $"{crossing.Width:0.0} wide"))}");
}

// ---------------------------------------------------------------------------------------------------------------
// E12: at a fixed 2-unit tile, how does acceptance change as the world (and so the raster) grows?
static void ScaleSweep(int seedCount, int[] sizes)
{
    Console.WriteLine($"Continent, default profile and options, seeds 0..{seedCount - 1}, 2 units per tile in every row.");
    if (sizes.Length == 0) sizes = [512, 1024, 2048];
    foreach (int size in sizes)
    {
        float extent = size * 2f;
        int accepted = 0;
        var reasons = new Dictionary<string, int>();
        var riverWidths = new List<int>();
        for (int seed = 0; seed < seedCount; seed++)
        {
            var options = new WorldGenerationOptions
            {
                Seed = seed,
                Size = new WorldSize(extent, extent, 2f),
                Gameplay = new GameplayProfile(),
            };
            try
            {
                WorldGenerator.GenerateDetailed(options);
                accepted++;
            }
            catch (GameplayGenerationException exception)
            {
                string reason = exception.Message.Split('.')[0];
                reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
                Console.WriteLine($"  {size}x{size} seed {seed} rejected: {exception.Message}");
            }

            // Widest river run along rows in the natural terrain, as a measure of channel width in tiles.
            var terrain = WorldGenerator.Generate(options with { Gameplay = null });
            var tiles = terrain.Tiles;
            var runs = new List<int>();
            for (int y = 0; y < size; y += 4)
            {
                int run = 0;
                for (int x = 0; x < size; x++)
                {
                    if (tiles[y * size + x].Biome == BiomeId.River) { run++; continue; }
                    if (run > 0) runs.Add(run);
                    run = 0;
                }
            }
            runs.Sort();
            if (runs.Count > 0) riverWidths.Add(runs[runs.Count / 2]);
        }
        riverWidths.Sort();
        int medianWidth = riverWidths.Count == 0 ? 0 : riverWidths[riverWidths.Count / 2];
        Console.WriteLine($"  {size}x{size} tiles = {extent} units: accepted {accepted}/{seedCount}; median east-west river run {medianWidth} tiles = {medianWidth * 2} units; " +
            "bridge limit 16 units" +
            (reasons.Count == 0 ? "" : "; rejections: " + string.Join("; ", reasons.Select(pair => $"{pair.Value}x {pair.Key}"))));
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E11: does today's generator accept the chosen scale (4096 units at 2 units per tile), and what does it produce?
static void ChosenScale()
{
    const double ScreenArea = 74.7 * 42.0;
    var shipped = WorldArchiveReader.ReadFromFile(ElderglenArchive);
    var cases = new List<(string Label, WorldGenerationOptions Options)>();
    foreach (int seed in new[] { 1337, 42, 8128, 7, 2026 })
        cases.Add(($"Continent seed {seed}", new WorldGenerationOptions { Seed = seed, Width = 2048, Height = 2048, Gameplay = new GameplayProfile { WorldExtent = 4096f } }));
    cases.Add(("Elderglen recipe at 4096 units", shipped.Map.Options with { Gameplay = shipped.Map.Options.Gameplay! with { WorldExtent = 4096f } }));
    foreach (int seed in new[] { 1337, 42 })
    {
        cases.Add(($"Island seed {seed}", new WorldGenerationOptions { Seed = seed, Width = 2048, Height = 2048, Shape = ContinentShape.Island, Gameplay = new GameplayProfile { WorldExtent = 4096f } }));
        cases.Add(($"Archipelago seed {seed}", new WorldGenerationOptions { Seed = seed, Width = 2048, Height = 2048, Shape = ContinentShape.Archipelago, Gameplay = new GameplayProfile { WorldExtent = 4096f } }));
    }

    Console.WriteLine("2048 x 2048 tiles, WorldExtent 4096 (2 units per tile), otherwise the default profile (player radius 1, road width 6, court radius 24).");
    foreach (var (label, options) in cases)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var result = WorldGenerator.GenerateDetailed(options);
            clock.Stop();
            var gameplay = result.Gameplay!;
            var quality = gameplay.Quality;
            float tileSize = gameplay.Traversal.Scale.TileSize;
            double playableArea = (double)quality.PlayableTiles * tileSize * tileSize;
            var tiles = result.Map.Tiles;
            long land = 0, coast = 0, road = 0;
            var depth = new List<float>();
            for (int index = 0; index < tiles.Length; index++)
            {
                var tile = tiles[index];
                if (tile.IsWater) continue;
                land++;
                if (tile.Biome is BiomeId.AncientRoad or BiomeId.RiverBridge) road++;
                if (tile.Biome is BiomeId.Beach or BiomeId.RockyShore or BiomeId.SaltMarsh) { coast++; depth.Add(tile.ShoreDistance * tileSize); }
            }
            depth.Sort();
            Console.WriteLine($"{label}: ACCEPTED in {clock.ElapsedMilliseconds} ms; tile {tileSize} units");
            Console.WriteLine($"    playable {playableArea:0} sq units = {playableArea / ScreenArea:0} screens; connected {100.0 * quality.PlayableTiles / quality.WalkableTiles:0.0}% of walkable land");
            Console.WriteLine($"    main route {quality.MainRouteLength:0} units = {quality.MainRouteLength / 10:0}..{quality.MainRouteLength / 4:0} s at 10..4 units/s; " +
                $"landmarks at {string.Join("/", gameplay.Landmarks.Select(landmark => landmark.RouteDistance.ToString("0")))} units");
            Console.WriteLine($"    landings {gameplay.Landings.Count}, to core {string.Join("/", gameplay.Landings.Select(landing => landing.TravelSecondsToCore.ToString("0")))} s at speed 6; " +
                $"approach ratio {quality.ApproachTravelRatio:0.00}; loop {quality.RegionalLoopLength:0} units");
            Console.WriteLine($"    regions {quality.RegionCount}, sites {quality.OptionalSites} ({playableArea / ScreenArea / Math.Max(1, quality.OptionalSites):0} screens per site), " +
                $"encounters {quality.EncounterLocations}, crossings {quality.CrossingCount} (repairs {quality.RouteRepairCrossings}), placement attempts {quality.PlacementAttempts}");
            Console.WriteLine($"    road and bridge tiles {100.0 * road / land:0.00}% of land; coastal band {100.0 * coast / land:0.00}% of land, median depth {(depth.Count == 0 ? 0 : depth[depth.Count / 2]):0.0} units; " +
                $"endgame danger {quality.EndgameDanger:0.00}; min route clearance {quality.MinimumRouteClearance:0.0}");
            if (label.StartsWith("Elderglen", StringComparison.Ordinal))
            {
                var original = shipped.Map.Tiles;
                long sameBiome = 0, sameElevation = 0;
                for (int index = 0; index < tiles.Length; index++)
                {
                    if (tiles[index].Biome == original[index].Biome) sameBiome++;
                    if (tiles[index].Elevation == original[index].Elevation) sameElevation++;
                }
                Console.WriteLine($"    against the shipped 1024-unit Elderglen raster: same biome on {100.0 * sameBiome / tiles.Length:0.00}% of tiles, same elevation on {100.0 * sameElevation / tiles.Length:0.00}%");
            }
        }
        catch (GameplayGenerationException exception)
        {
            Console.WriteLine($"{label}: REJECTED after {clock.ElapsedMilliseconds} ms: {exception.Message}");
            foreach (System.Collections.DictionaryEntry entry in exception.Data) Console.WriteLine($"    {entry.Key} = {entry.Value}");
        }
    }

    foreach (float radius in new[] { 1f, 0.5f, 0.35f })
    {
        try
        {
            new GameplayProfile { WorldExtent = 4096f, PlayerRadius = radius }.GetScale(shipped.Map);
            Console.WriteLine($"Profile with player radius {radius} at 2 units per tile: accepted by GetScale");
        }
        catch (ArgumentException exception)
        {
            Console.WriteLine($"Profile with player radius {radius} at 2 units per tile: rejected - {exception.Message}");
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E10: is the endgame biome rare because danger cannot reach its threshold at the default strength?
static void BlightThreshold()
{
    Console.WriteLine("Continent, 512x512, seeds 0..19. Blightlands line is 1 - 0.16 * strength; danger is clamped to strength.");
    foreach (float strength in new[] { 0.85f, 0.95f, 1f })
    {
        double blight = 0, volcanic = 0, ash = 0, maxDanger = 0, atLine = 0;
        const int seeds = 20;
        for (int seed = 0; seed < seeds; seed++)
        {
            var map = WorldGenerator.Generate(new WorldGenerationOptions { Seed = seed, Width = 512, Height = 512, DifficultyStrength = strength });
            long land = 0, blightTiles = 0, volcanicTiles = 0, ashTiles = 0, above = 0;
            float highest = 0f;
            float line = 1f - 0.16f * strength;
            foreach (var tile in map.Tiles)
            {
                if (tile.IsWater) continue;
                land++;
                highest = Math.Max(highest, tile.Danger);
                if (tile.Danger >= line) above++;
                if (tile.Biome == BiomeId.Blightlands) blightTiles++;
                else if (tile.Biome == BiomeId.Volcanic) volcanicTiles++;
                else if (tile.Biome == BiomeId.AshWaste) ashTiles++;
            }
            blight += 100.0 * blightTiles / land / seeds;
            volcanic += 100.0 * volcanicTiles / land / seeds;
            ash += 100.0 * ashTiles / land / seeds;
            atLine += 100.0 * above / land / seeds;
            maxDanger += highest / (double)seeds;
        }
        Console.WriteLine($"  strength {strength:0.00}: Blightlands line {1f - 0.16f * strength:0.000}, mean highest land danger {maxDanger:0.000}, " +
            $"land at or above the line {atLine:0.000}%, Blightlands {blight:0.000}% of land, Volcanic {volcanic:0.00}%, AshWaste {ash:0.00}%");
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E9: how varied is the published gameplay content of the shipped world?
static void ContentVariety()
{
    var gameplay = WorldArchiveReader.ReadFromFile(ElderglenArchive).Gameplay!;
    float tileSize = gameplay.Traversal.Scale.TileSize;
    Console.WriteLine("Regions:");
    foreach (var region in gameplay.Regions.Regions)
        Console.WriteLine($"  {region.Id,2} {region.Theme,-17} area {region.TileCount * tileSize * tileSize,8:0} sq units  mean danger {region.AverageDanger:0.00}  neighbours {region.Neighbors.Count}");
    Console.WriteLine("Region themes: " + string.Join(", ", gameplay.Regions.Regions.GroupBy(region => region.Theme).OrderByDescending(group => group.Count())
        .Select(group => $"{group.Key} x{group.Count()}")));
    Console.WriteLine("Sites by recipe: " + string.Join(", ", gameplay.Sites.GroupBy(site => site.RecipeId).OrderByDescending(group => group.Count())
        .Select(group => $"{group.Key} x{group.Count()}")));
    Console.WriteLine("Sites by kind: " + string.Join(", ", gameplay.Sites.GroupBy(site => site.Kind).Select(group => $"{group.Key} x{group.Count()}")));
    Console.WriteLine("Encounters by family: " + string.Join(", ", gameplay.Encounters.GroupBy(encounter => encounter.Family).OrderByDescending(group => group.Count())
        .Select(group => $"{group.Key} x{group.Count()}")));
    Console.WriteLine("Encounter tiers: " + string.Join(", ", gameplay.Encounters.GroupBy(encounter => encounter.Tier).OrderBy(group => group.Key)
        .Select(group => $"{group.Key} x{group.Count()}")));
    Console.WriteLine("Landmarks: " + string.Join(", ", gameplay.Landmarks.Select(landmark =>
        $"{landmark.Name} r={landmark.Radius:0.0} at {landmark.RouteDistance:0} units, danger {landmark.TargetDanger:0.00}")));
    if (gameplay.RoadNetwork is { } network)
        Console.WriteLine($"Road network: {network.Roads.Count} roads, loop {network.RegionalLoop.Length:0} units, total " +
            $"{network.Roads.Sum(road => road.Route.Length) + gameplay.Routes.Sum(route => route.Length):0} units of road; " +
            $"landings to core {string.Join("/", network.Landings.Select(landing => landing.TravelSecondsToCore.ToString("0")))} s at speed {gameplay.Profile.MovementSpeed}");
    Console.WriteLine($"Crossings: {gameplay.Crossings.Count}; quality: connected {100.0 * gameplay.Quality.PlayableTiles / gameplay.Quality.WalkableTiles:0.0}% of walkable land, " +
        $"endgame danger {gameplay.Quality.EndgameDanger:0.00}");
}

// ---------------------------------------------------------------------------------------------------------------
// E8: what do the whole-map building blocks that gameplay construction calls repeatedly cost at 2048x2048?
static void BuildingBlocks()
{
    var package = WorldArchiveReader.ReadFromFile(ElderglenArchive);
    var map = package.Map;
    var gameplay = package.Gameplay!;
    var profile = gameplay.Profile;
    double Time(Action action, int repeats = 3)
    {
        var samples = new double[repeats];
        for (int index = 0; index < repeats; index++)
        {
            var clock = Stopwatch.StartNew();
            action();
            samples[index] = clock.Elapsed.TotalMilliseconds;
        }
        Array.Sort(samples);
        return samples[repeats / 2];
    }

    TraversalMap traversal = TraversalPlanner.Build(map, profile);
    Console.WriteLine($"{map.Width}x{map.Height}, medians of 3 runs, single thread:");
    Console.WriteLine($"  TraversalPlanner.Build (clearance field):        {Time(() => traversal = TraversalPlanner.Build(map, profile)),8:0} ms");
    Console.WriteLine($"  ConnectivityMap.Build (player radius):           {Time(() => ConnectivityMap.Build(traversal, profile.PlayerRadius)),8:0} ms");
    Console.WriteLine($"  RegionPlanner.Build (includes one connectivity): {Time(() => RegionPlanner.Build(traversal, gameplay.Entry)),8:0} ms");
    float routeRadius = Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f;
    WorldRoute? route = null;
    Console.WriteLine($"  RoutePlanner.Find entry -> endgame (new arrays):  {Time(() => route = RoutePlanner.Find(traversal, gameplay.Entry, gameplay.Landmark.Center, routeRadius)),8:0} ms" +
        $"  ({route?.Tiles.Count} tiles)");
    var costs = new int[map.TileCount];
    Console.WriteLine($"  Array.Fill of the per-search cost array ({map.TileCount * 4 / (1024 * 1024)} MiB): {Time(() => Array.Fill(costs, int.MaxValue), 9),8:0.0} ms");
    Console.WriteLine($"  WorldFingerprint.Compute:                        {Time(() => WorldFingerprint.Compute(map)),8:0} ms");
    int roads = gameplay.RoadNetwork?.Roads.Count ?? 0;
    Console.WriteLine($"  Published roads in this world: {roads} network roads + {gameplay.Routes.Count} progression routes");
}

// ---------------------------------------------------------------------------------------------------------------
// E7: how does the reference reader respond to a damaged or tampered archive? Everything stays in memory.
static void ReaderRobustness()
{
    var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = 1337, Gameplay = new GameplayProfile() });
    using var original = new MemoryStream();
    WorldArchiveWriter.Write(result, original);
    byte[] baseline = original.ToArray();
    Try("unmodified archive", baseline);

    Try("manifest lists one chunk fewer (entries still present)", Rewrite(baseline, (name, bytes) =>
        name == "manifest.json" ? EditManifest(bytes, chunks => chunks.RemoveAt(chunks.Count - 1)) : bytes));
    Try("chunk tileX moved so the chunk crosses the right edge", Rewrite(baseline, (name, bytes) =>
        name == "manifest.json" ? EditManifest(bytes, chunks => chunks[0]!["tileX"] = 400) : bytes));
    Try("chunk tileY far outside the map", Rewrite(baseline, (name, bytes) =>
        name == "manifest.json" ? EditManifest(bytes, chunks => chunks[0]!["tileY"] = 100000) : bytes));
    Try("two chunks claim the same tiles", Rewrite(baseline, (name, bytes) =>
        name == "manifest.json" ? EditManifest(bytes, chunks => { chunks[1]!["tileX"] = 0; chunks[1]!["tileY"] = 0; }) : bytes));
    Try("gameplay metadata edited (endgame landmark renamed and moved)", Rewrite(baseline, (name, bytes) =>
    {
        if (name != "metadata/gameplay.json") return bytes;
        var node = System.Text.Json.Nodes.JsonNode.Parse(bytes)!;
        node["landmark"]!["name"] = "Tampered";
        node["landmark"]!["center"]!["x"] = 5;
        node["entry"]!["x"] = 7;
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }));

    static void Try(string label, byte[] archive)
    {
        try
        {
            using var stream = new MemoryStream(archive);
            var package = WorldArchiveReader.Read(stream);
            bool verified = package.VerifyIntegrity(out string? error);
            Console.WriteLine($"{label}\n    Read: succeeded; VerifyIntegrity: {(verified ? "PASS" : "FAIL - " + error?.Split(':')[0])}; " +
                $"landmark '{package.Gameplay?.Landmark.Name}' at {package.Gameplay?.Landmark.Center}; entry {package.Gameplay?.Entry}");
        }
        catch (Exception exception)
        {
            Console.WriteLine($"{label}\n    Read: threw {exception.GetType().Name}: {exception.Message.Split('\n')[0]}");
        }
    }

    static byte[] EditManifest(byte[] bytes, Action<System.Text.Json.Nodes.JsonArray> edit)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(bytes)!;
        edit(node["chunks"]!.AsArray());
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }

    static byte[] Rewrite(byte[] archive, Func<string, byte[], byte[]> transform)
    {
        using var input = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var entry in input.Entries)
            {
                var bytes = new byte[entry.Length];
                using (var stream = entry.Open()) stream.ReadExactly(bytes);
                using var target = zip.CreateEntry(entry.FullName, CompressionLevel.Fastest).Open();
                target.Write(transform(entry.FullName, bytes));
            }
        return output.ToArray();
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E1b: which catalogue biomes actually appear under default options?
static void BiomeReachability(int seedCount)
{
    var ids = Enum.GetValues<BiomeId>();
    foreach (ContinentShape shape in Enum.GetValues<ContinentShape>())
    {
        var mean = new double[ids.Length];
        var present = new int[ids.Length];
        var distinct = new List<int>();
        for (int seed = 0; seed < seedCount; seed++)
        {
            var map = WorldGenerator.Generate(new WorldGenerationOptions { Seed = seed, Width = 512, Height = 512, Shape = shape });
            var counts = new long[ids.Length];
            long land = 0;
            foreach (var tile in map.Tiles)
            {
                counts[(int)tile.Biome]++;
                if (!tile.IsWater) land++;
            }
            int seen = 0;
            for (int index = 0; index < ids.Length; index++)
            {
                bool water = Biomes.Get((BiomeId)index).IsWater;
                double share = 100.0 * counts[index] / (water ? map.TileCount : land);
                mean[index] += share / seedCount;
                if (share >= 0.5) { present[index]++; if (!water) seen++; }
            }
            distinct.Add(seen);
        }
        distinct.Sort();
        Console.WriteLine($"{shape}: {seedCount} seeds at 512x512, default options. Land biomes with at least 0.5% of land per world: " +
            $"min {distinct[0]}, median {distinct[distinct.Count / 2]}, max {distinct[^1]}");
        Console.WriteLine($"  {"Biome",-16}{"mean share %",14}{"worlds with >= 0.5%",22}");
        foreach (int index in Enumerable.Range(0, ids.Length).OrderBy(index => present[index]).ThenBy(index => mean[index]))
            Console.WriteLine($"  {(BiomeId)index,-16}{mean[index],14:0.000}{present[index] + "/" + seedCount,22}{(Biomes.Get((BiomeId)index).IsWater ? "   (share of map)" : "")}");
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E5b: does exporting the same world twice, or on another platform, give the same hashes?
static void Reproducibility(string outputDirectory)
{
    Directory.CreateDirectory(outputDirectory);
    var small = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = 1337, Gameplay = new GameplayProfile() });
    string first = Path.Combine(outputDirectory, "repro-a.pworld"), second = Path.Combine(outputDirectory, "repro-b.pworld");
    WorldArchiveWriter.WriteToFile(small, first);
    Thread.Sleep(4000);
    WorldArchiveWriter.WriteToFile(small, second);
    Console.WriteLine("Same in-memory world exported twice, four seconds apart, on this machine:");
    foreach (string path in new[] { first, second })
    {
        var package = WorldArchiveReader.ReadFromFile(path);
        Console.WriteLine($"  {Path.GetFileName(path)}  file SHA-256 {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))[..16]}...  " +
            $"contentHash {package.Manifest.ContentHash[..16]}...  fingerprint {package.Manifest.Fingerprint[..16]}...");
    }

    var shipped = WorldArchiveReader.ReadFromFile(ElderglenArchive);
    var regenerated = WorldGenerator.GenerateDetailed(shipped.Map.Options);
    string native = Path.Combine(outputDirectory, "elderglen-native.pworld");
    WorldArchiveWriter.WriteToFile(regenerated, native);
    var nativePackage = WorldArchiveReader.ReadFromFile(native);
    Console.WriteLine("Elderglen recipe: shipped browser export versus a native Windows export of the regenerated world:");
    Console.WriteLine($"  fingerprint  shipped {shipped.Manifest.Fingerprint[..16]}...  native {nativePackage.Manifest.Fingerprint[..16]}...  equal: {shipped.Manifest.Fingerprint == nativePackage.Manifest.Fingerprint}");
    Console.WriteLine($"  contentHash  shipped {shipped.Manifest.ContentHash[..16]}...  native {nativePackage.Manifest.ContentHash[..16]}...  equal: {shipped.Manifest.ContentHash == nativePackage.Manifest.ContentHash}");
    Console.WriteLine($"  file bytes   shipped {new FileInfo(ElderglenArchive).Length:N0}  native {new FileInfo(native).Length:N0}");
    using (var shippedZip = ZipFile.OpenRead(ElderglenArchive))
    using (var nativeZip = ZipFile.OpenRead(native))
    {
        int identicalChunks = 0, differentChunks = 0;
        foreach (var entry in shippedZip.Entries.Where(entry => entry.FullName.EndsWith(".bin", StringComparison.Ordinal)))
        {
            var other = nativeZip.GetEntry(entry.FullName);
            if (other is not null && Read(entry).AsSpan().SequenceEqual(Read(other))) identicalChunks++; else differentChunks++;
        }
        Console.WriteLine($"  binary chunk entries identical: {identicalChunks}; different: {differentChunks}");
        foreach (string name in new[] { "metadata/gameplay.json", "metadata/hydrology.json" })
        {
            string a = Encoding.UTF8.GetString(Read(shippedZip.GetEntry(name)!)), b = Encoding.UTF8.GetString(Read(nativeZip.GetEntry(name)!));
            Console.WriteLine($"  {name}: raw bytes equal {a == b}; equal after normalising line endings {a.Replace("\r\n", "\n") == b.Replace("\r\n", "\n")}");
        }
    }
    File.Delete(native);

    static byte[] Read(ZipArchiveEntry entry)
    {
        var bytes = new byte[entry.Length];
        using var stream = entry.Open();
        stream.ReadExactly(bytes);
        return bytes;
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E1: does the same recipe produce the same kind of world at different raster resolutions?
static void ResolutionDependence(int[] sizes)
{
    const float extent = 1024f;
    int[] seeds = [1337, 42, 8128];
    if (sizes.Length == 0) sizes = [512, 1024, 2048];
    var ids = Enum.GetValues<BiomeId>();
    Console.WriteLine($"Terrain only (Gameplay = null), default options, WorldExtent {extent}, seeds {string.Join(",", seeds)}; values are means over seeds.");
    var rows = new List<(int Size, Dictionary<string, double> Values)>();
    foreach (int size in sizes)
    {
        float tileSize = extent / size;
        var sums = new Dictionary<string, double>();
        void Add(string key, double value) => sums[key] = sums.GetValueOrDefault(key) + value / seeds.Length;
        foreach (int seed in seeds)
        {
            var clock = Stopwatch.StartNew();
            var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
            {
                Seed = seed,
                Size = new WorldSize(extent, extent, tileSize),
            });
            clock.Stop();
            var tiles = result.Map.Tiles;
            var counts = new long[ids.Length];
            long land = 0;
            double moisture = 0, temperature = 0;
            long steep = 0, flat = 0;
            var slopes = new List<float>();
            var band = new List<float>();
            int stride = Math.Max(1, tiles.Length / 400_000);
            for (int index = 0; index < tiles.Length; index++)
            {
                var tile = tiles[index];
                counts[(int)tile.Biome]++;
                if (tile.IsWater) continue;
                land++;
                moisture += tile.Moisture;
                temperature += tile.Temperature;
                if (tile.Slope > 0.055f) steep++;
                if (tile.Slope < 0.02f) flat++;
                if (index % stride == 0) slopes.Add(tile.Slope);
                if (tile.Biome is BiomeId.Beach or BiomeId.RockyShore or BiomeId.SaltMarsh) band.Add(tile.ShoreDistance * tileSize);
            }
            slopes.Sort();
            band.Sort();
            int tileCount = tiles.Length;
            double Land(params BiomeId[] biomes) => 100.0 * biomes.Sum(biome => counts[(int)biome]) / land;
            double Map(params BiomeId[] biomes) => 100.0 * biomes.Sum(biome => counts[(int)biome]) / tileCount;
            Add("ms", clock.ElapsedMilliseconds);
            Add("land % of map", 100.0 * land / tileCount);
            Add("coast band % land", Land(BiomeId.Beach, BiomeId.RockyShore, BiomeId.SaltMarsh));
            Add("  Beach", Land(BiomeId.Beach));
            Add("  RockyShore", Land(BiomeId.RockyShore));
            Add("  SaltMarsh", Land(BiomeId.SaltMarsh));
            Add("coast band p50 depth (units)", band.Count == 0 ? 0 : band[band.Count / 2]);
            Add("coast band p95 depth (units)", band.Count == 0 ? 0 : band[(int)(band.Count * 0.95)]);
            Add("Marsh", Land(BiomeId.Marsh));
            Add("Grass+Savanna+Shrub", Land(BiomeId.Grassland, BiomeId.Savanna, BiomeId.Shrubland));
            Add("Forests (3)", Land(BiomeId.TemperateForest, BiomeId.Rainforest, BiomeId.BorealForest));
            Add("Desert", Land(BiomeId.Desert));
            Add("Badlands", Land(BiomeId.Badlands));
            Add("Tundra", Land(BiomeId.Tundra));
            Add("AlpineMeadow", Land(BiomeId.AlpineMeadow));
            Add("RockyMountain", Land(BiomeId.RockyMountain));
            Add("SnowPeak", Land(BiomeId.SnowPeak));
            Add("Glacier", Land(BiomeId.Glacier));
            Add("Ash+Volcanic+Blight", Land(BiomeId.AshWaste, BiomeId.Volcanic, BiomeId.Blightlands));
            Add("River % map", Map(BiomeId.River));
            Add("Stream % map", Map(BiomeId.Stream));
            Add("Lake % map", Map(BiomeId.Lake));
            Add("lakes (count)", result.Hydrology?.Lakes.Count ?? 0);
            Add("mean land moisture", moisture / land);
            Add("mean land temperature", temperature / land);
            Add("median slope / tile", slopes[slopes.Count / 2]);
            Add("median slope / world unit", slopes[slopes.Count / 2] / tileSize);
            Add("% land slope > 0.055 (RockyShore rule)", 100.0 * steep / land);
            Add("% land slope < 0.02 (SaltMarsh rule)", 100.0 * flat / land);
        }
        rows.Add((size, sums));
    }

    Console.WriteLine();
    Console.Write($"{"Metric",-42}");
    foreach (var row in rows) Console.Write($"{row.Size + "^2 (" + (extent / row.Size).ToString("0.###") + " u/tile)",22}");
    Console.WriteLine();
    foreach (string key in rows[0].Values.Keys)
    {
        Console.Write($"{key,-42}");
        foreach (var row in rows) Console.Write($"{row.Values[key],22:0.####}");
        Console.WriteLine();
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E4: is a browser (WASM) export reproducible by the native generator?
static void Determinism()
{
    var package = WorldArchiveReader.ReadFromFile(ElderglenArchive);
    var options = package.Map.Options;
    Console.WriteLine($"Archive: generator v{package.Manifest.GeneratorVersion}, layout v{package.Manifest.GameplayLayoutVersion}, " +
        $"{options.Width}x{options.Height}, seed {options.Seed}, tile {package.Manifest.Dimensions.TileSize}");
    Console.WriteLine($"Current code: generator v{WorldGenerator.AlgorithmVersion}, layout v{GameplayWorld.LayoutVersion}, fingerprint v{WorldFingerprint.FormatVersion}");
    Console.WriteLine($"Archive fingerprint (manifest): {package.Manifest.Fingerprint}");
    Console.WriteLine($"Archive fingerprint (recomputed from tiles): {WorldFingerprint.Compute(package.Map)}");

    var clock = Stopwatch.StartNew();
    var native = WorldGenerator.GenerateDetailed(options);
    clock.Stop();
    string fingerprint = WorldFingerprint.Compute(native.Map);
    Console.WriteLine($"Native regeneration: {clock.ElapsedMilliseconds} ms; fingerprint {fingerprint}");
    Console.WriteLine("Pass timings (ms): " + string.Join(", ", native.Timings.Select(timing => $"{timing.Pass} {timing.Milliseconds}")));
    Console.WriteLine(fingerprint == package.Manifest.Fingerprint ? "RESULT: native == archive (byte-identical terrain)" : "RESULT: native != archive");

    var first = package.Map.Tiles;
    var second = native.Map.Tiles;
    long biome = 0, elevation = 0, temperature = 0, moisture = 0, flow = 0, danger = 0, shore = 0, slope = 0, any = 0;
    float maxElevation = 0;
    for (int index = 0; index < first.Length; index++)
    {
        var a = first[index];
        var b = second[index];
        bool differs = false;
        if (a.Biome != b.Biome) { biome++; differs = true; }
        if (a.Elevation != b.Elevation) { elevation++; differs = true; maxElevation = Math.Max(maxElevation, Math.Abs(a.Elevation - b.Elevation)); }
        if (a.Temperature != b.Temperature) { temperature++; differs = true; }
        if (a.Moisture != b.Moisture) { moisture++; differs = true; }
        if (a.RiverFlow != b.RiverFlow) { flow++; differs = true; }
        if (a.Danger != b.Danger) { danger++; differs = true; }
        if (a.ShoreDistance != b.ShoreDistance) { shore++; differs = true; }
        if (a.Slope != b.Slope) { slope++; differs = true; }
        if (differs) any++;
    }
    Console.WriteLine($"Differing tiles: {any} of {first.Length} ({100.0 * any / first.Length:0.####}%)");
    Console.WriteLine($"  biome {biome}, elevation {elevation} (max delta {maxElevation:0.######}), temperature {temperature}, moisture {moisture}, " +
        $"flow {flow}, danger {danger}, shore {shore}, slope {slope}");
    if (package.Gameplay is { } archived && native.Gameplay is { } regenerated)
    {
        Console.WriteLine($"Entry archive {archived.Entry} vs native {regenerated.Entry}; endgame {archived.Landmark.Center} vs {regenerated.Landmark.Center}");
        Console.WriteLine($"Sites {archived.Sites.Count} vs {regenerated.Sites.Count}; encounters {archived.Encounters.Count} vs {regenerated.Encounters.Count}; " +
            $"main route {archived.Routes[0].Length:0.0} vs {regenerated.Routes[0].Length:0.0} units");
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E2: how much structure does the shipped map have at the scale the game is played at?
static void Openness()
{
    var package = WorldArchiveReader.ReadFromFile(ElderglenArchive);
    var map = package.Map;
    var gameplay = package.Gameplay!;
    float tileSize = package.Manifest.Dimensions.TileSize;
    int width = map.Width, height = map.Height;
    var tiles = map.Tiles;

    long land = 0, landBlocked = 0, water = 0, waterPassable = 0, playable = 0;
    var landBiome = new long[Biomes.Count];
    for (int index = 0; index < tiles.Length; index++)
    {
        var info = Biomes.Get(tiles[index].Biome);
        if (info.IsWater) { water++; if (info.IsPassable) waterPassable++; }
        else { land++; landBiome[(int)tiles[index].Biome]++; if (!info.IsPassable) landBlocked++; }
        if (gameplay.Regions.RegionAt(index % width, index / width) != 0) playable++;
    }
    Console.WriteLine($"Map {width}x{height} at {tileSize} units/tile = {width * tileSize} x {height * tileSize} world units");
    Console.WriteLine($"Land tiles {land} ({100.0 * land / tiles.Length:0.0}% of map); water tiles {water} (wadeable stream {waterPassable})");
    Console.WriteLine($"Land tiles the generator treats as impassable: {landBlocked} ({100.0 * landBlocked / land:0.000}% of land) - glacier only");
    Console.WriteLine($"Playable (region-assigned) tiles: {playable} = {playable * tileSize * tileSize:0} square units");
    Console.WriteLine("Land biome shares: " + string.Join(", ", Enumerable.Range(0, Biomes.Count).Where(i => landBiome[i] > 0)
        .OrderByDescending(i => landBiome[i]).Select(i => $"{(BiomeId)i} {100.0 * landBiome[i] / land:0.0}%")));

    // Clearance = distance to the nearest generator-blocked tile (water, glacier, map edge).
    var clearances = new List<float>();
    for (int y = 0; y < height; y += 3)
        for (int x = 0; x < width; x += 3)
            if (gameplay.Regions.RegionAt(x, y) != 0) clearances.Add(gameplay.Traversal.ClearanceAt(x, y));
    clearances.Sort();
    float P(double q) => clearances[(int)Math.Min(clearances.Count - 1, clearances.Count * q)];
    Console.WriteLine($"Distance from a playable tile to the nearest blocker (world units): p10 {P(.1):0.0}, p25 {P(.25):0.0}, median {P(.5):0.0}, p75 {P(.75):0.0}, p90 {P(.9):0.0}, max {P(1):0.0}");
    Console.WriteLine($"  playable tiles further than 10.5 units from any blocker: {100.0 * clearances.Count(c => c > 10.5f) / clearances.Count:0.0}%");
    Console.WriteLine($"  playable tiles further than 21 units from any blocker:   {100.0 * clearances.Count(c => c > 21f) / clearances.Count:0.0}%");

    // What is inside one game screen? Reference camera: 42 world units deep; 16:9 gives about 74.7 wide.
    int windowWidth = (int)MathF.Round(74.7f / tileSize), windowHeight = (int)MathF.Round(42f / tileSize);
    var random = new Random(12345);
    var distinct = new List<int>();
    var dominant = new List<double>();
    var blockedShare = new List<double>();
    var relief = new List<double>();
    var tiers = new List<int>();
    int noBlocker = 0, samples = 0;
    while (samples < 2000)
    {
        int cx = random.Next(width), cy = random.Next(height);
        if (gameplay.Regions.RegionAt(cx, cy) == 0) continue;
        int x0 = cx - windowWidth / 2, y0 = cy - windowHeight / 2;
        if (x0 < 0 || y0 < 0 || x0 + windowWidth > width || y0 + windowHeight > height) continue;
        samples++;
        var counts = new int[Biomes.Count];
        var tierSeen = new bool[6];
        int blocked = 0;
        float low = 1f, high = 0f;
        for (int y = y0; y < y0 + windowHeight; y++)
            for (int x = x0; x < x0 + windowWidth; x++)
            {
                var tile = tiles[y * width + x];
                counts[(int)tile.Biome]++;
                tierSeen[(int)tile.Tier] = true;
                if (!Biomes.Get(tile.Biome).IsPassable) blocked++;
                low = Math.Min(low, tile.Elevation);
                high = Math.Max(high, tile.Elevation);
            }
        int total = windowWidth * windowHeight;
        distinct.Add(counts.Count(count => count > total / 100));
        dominant.Add(100.0 * counts.Max() / total);
        blockedShare.Add(100.0 * blocked / total);
        relief.Add((high - low) * package.Manifest.Dimensions.HeightScale);
        tiers.Add(tierSeen.Count(seen => seen));
        if (blocked == 0) noBlocker++;
    }
    double Median(List<double> values) { var sorted = values.Order().ToArray(); return sorted[sorted.Length / 2]; }
    Console.WriteLine($"Screen-sized windows ({windowWidth}x{windowHeight} tiles = 74.7x42 units), {samples} samples centred on playable tiles:");
    Console.WriteLine($"  biomes covering >1% of the screen: median {distinct.Order().ElementAt(samples / 2)}, p90 {distinct.Order().ElementAt(samples * 9 / 10)}");
    Console.WriteLine($"  share of the screen taken by its dominant biome: median {Median(dominant):0.0}%");
    Console.WriteLine($"  generator-blocked share of the screen: median {Median(blockedShare):0.00}%; screens with no blocked tile at all: {100.0 * noBlocker / samples:0.0}%");
    Console.WriteLine($"  elevation relief across the screen at height scale {package.Manifest.Dimensions.HeightScale}: median {Median(relief):0.00} units");
    Console.WriteLine($"  danger tiers present on one screen: median {tiers.Order().ElementAt(samples / 2)}");
    Console.WriteLine($"Main route {gameplay.Routes[0].Length:0.0} units; at 4..10 units/s that is {gameplay.Routes[0].Length / 10:0}..{gameplay.Routes[0].Length / 4:0} s of travel.");
    Console.WriteLine($"Sites {gameplay.Sites.Count}, encounters {gameplay.Encounters.Count}, landmarks {gameplay.Landmarks.Count}, landings {gameplay.Landings.Count}, regions {gameplay.Regions.Regions.Count}");
    Console.WriteLine($"Endgame court radius {gameplay.Landmark.Radius} units; landing safe radius {gameplay.Landings[0].SafeRadius} units");
}

// ---------------------------------------------------------------------------------------------------------------
// E3: what does the 11-byte interleaved terrain layout cost, and what would a planar layout save?
static void Compression()
{
    using var zip = ZipFile.OpenRead(ElderglenArchive);
    using var manifest = JsonDocument.Parse(zip.GetEntry("manifest.json")!.Open());
    string[] fields = ["biome", "temperature", "moisture", "riverFlow", "danger", "elevation", "shoreDistance", "slope"];
    int[] offsets = [0, 1, 2, 3, 4, 5, 7, 9];
    int[] sizes = [1, 1, 1, 1, 1, 2, 2, 2];
    long baselineZip = 0, raw = 0, interleaved = 0, planar = 0, planarDelta = 0, subset = 0, subsetQuantised = 0;
    var perFieldPlain = new long[fields.Length];
    var perFieldDelta = new long[fields.Length];
    int chunks = 0;
    foreach (var chunk in manifest.RootElement.GetProperty("chunks").EnumerateArray())
    {
        var entry = zip.GetEntry(chunk.GetProperty("terrainEntry").GetString()!)!;
        int width = chunk.GetProperty("width").GetInt32(), height = chunk.GetProperty("height").GetInt32();
        var bytes = new byte[entry.Length];
        using (var stream = entry.Open()) stream.ReadExactly(bytes);
        baselineZip += entry.CompressedLength;
        raw += bytes.Length;
        interleaved += Deflate(bytes);
        chunks++;

        var plainAll = new MemoryStream();
        var deltaAll = new MemoryStream();
        var subsetAll = new MemoryStream();
        var subsetQuantisedAll = new MemoryStream();
        for (int field = 0; field < fields.Length; field++)
        {
            byte[] plain = Plane(bytes, width, height, offsets[field], sizes[field], delta: false);
            byte[] delta = Plane(bytes, width, height, offsets[field], sizes[field], delta: true);
            perFieldPlain[field] += Deflate(plain);
            perFieldDelta[field] += Deflate(delta);
            plainAll.Write(plain);
            deltaAll.Write(delta);
            if (fields[field] is "biome" or "danger" or "elevation") subsetAll.Write(delta);
            if (fields[field] is "biome" or "danger") subsetQuantisedAll.Write(delta);
        }
        // The game keeps only the high byte of elevation.
        var high = new byte[width * height];
        for (int index = 0; index < high.Length; index++) high[index] = bytes[index * 11 + 6];
        subsetQuantisedAll.Write(DeltaBytes(high, width, height));
        planar += Deflate(plainAll.ToArray());
        planarDelta += Deflate(deltaAll.ToArray());
        subset += Deflate(subsetAll.ToArray());
        subsetQuantised += Deflate(subsetQuantisedAll.ToArray());
    }

    Console.WriteLine($"{chunks} terrain chunks, {raw:N0} raw bytes (11 bytes/tile)");
    Console.WriteLine($"  as shipped in the zip:                     {baselineZip,12:N0} bytes");
    Console.WriteLine($"  A. interleaved, re-deflated (control):     {interleaved,12:N0} bytes");
    Console.WriteLine($"  B. planar (one plane per field):           {planar,12:N0} bytes  ({100.0 * planar / interleaved:0.0}% of A)");
    Console.WriteLine($"  C. planar + left/up delta:                 {planarDelta,12:N0} bytes  ({100.0 * planarDelta / interleaved:0.0}% of A)");
    Console.WriteLine($"  D. only fields the game reads (biome, danger, elevation u16), planar + delta: {subset:N0} bytes ({100.0 * subset / interleaved:0.0}% of A)");
    Console.WriteLine($"  E. as D but elevation as the u8 the game keeps: {subsetQuantised:N0} bytes ({100.0 * subsetQuantised / interleaved:0.0}% of A)");
    Console.WriteLine("  Per field (deflated, summed over chunks): plain -> delta");
    for (int field = 0; field < fields.Length; field++)
        Console.WriteLine($"    {fields[field],-14} {perFieldPlain[field],12:N0} -> {perFieldDelta[field],12:N0}");

    static byte[] Plane(byte[] source, int width, int height, int offset, int size, bool delta)
    {
        int count = width * height;
        if (size == 1)
        {
            var plane = new byte[count];
            for (int index = 0; index < count; index++) plane[index] = source[index * 11 + offset];
            return delta ? DeltaBytes(plane, width, height) : plane;
        }
        var values = new ushort[count];
        for (int index = 0; index < count; index++) values[index] = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(index * 11 + offset, 2));
        var output = new byte[count * 2];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                ushort value = values[index];
                if (delta)
                {
                    int predicted = x > 0 ? values[index - 1] : y > 0 ? values[index - width] : 0;
                    short difference = (short)(value - predicted);
                    value = (ushort)((difference << 1) ^ (difference >> 15));
                }
                output[index] = (byte)value;                 // low plane first, then the high plane
                output[count + index] = (byte)(value >> 8);
            }
        return output;
    }

    static byte[] DeltaBytes(byte[] plane, int width, int height)
    {
        var output = new byte[plane.Length];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                int predicted = x > 0 ? plane[index - 1] : y > 0 ? plane[index - width] : 0;
                output[index] = (byte)(plane[index] - predicted);
            }
        return output;
    }

    static long Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(data);
        return output.Length;
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E5: are archive metadata bytes (and therefore ContentHash) the same on every platform?
static void Newlines(string outputDirectory)
{
    Directory.CreateDirectory(outputDirectory);
    string path = Path.Combine(outputDirectory, "native-512.pworld");
    var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = 1337, Gameplay = new GameplayProfile() });
    WorldArchiveWriter.WriteToFile(result, path);
    Report("native Windows export", path);
    Report("shipped Elderglen export", ElderglenArchive);
    Console.WriteLine($"Environment.NewLine length on this runtime: {Environment.NewLine.Length}");

    static void Report(string label, string archive)
    {
        using var zip = ZipFile.OpenRead(archive);
        foreach (string name in new[] { "manifest.json", "metadata/gameplay.json", "metadata/hydrology.json" })
        {
            using var reader = new StreamReader(zip.GetEntry(name)!.Open(), Encoding.UTF8);
            string text = reader.ReadToEnd();
            int crlf = 0, lf = 0;
            for (int index = 0; index < text.Length; index++)
                if (text[index] == '\n') { if (index > 0 && text[index - 1] == '\r') crlf++; else lf++; }
            Console.WriteLine($"{label,-26} {name,-24} CRLF {crlf,7}  bare LF {lf,7}");
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------
// E6: feasibility of rule-driven obstacle scatter on the shipped map, using only data the archive already has.
static void Obstacles()
{
    var package = WorldArchiveReader.ReadFromFile(ElderglenArchive);
    var map = package.Map;
    var gameplay = package.Gameplay!;
    float tileSize = package.Manifest.Dimensions.TileSize;
    int width = map.Width, height = map.Height, count = width * height;
    var tiles = map.Tiles.ToArray();
    uint worldSeed = unchecked((uint)map.Options.Seed);

    const float minimumGap = 3f;          // free space kept between an obstacle and every other blocker
    const float reservationMargin = 2f;   // extra free space beyond roads, courts, landings, sites and no-spawn areas
    Rule[] rules =
    [
        new("alpine-boulders", [BiomeId.Tundra, BiomeId.AlpineMeadow, BiomeId.RockyMountain, BiomeId.SnowPeak], 6f, 0.75f, 2f, 40f, 0.45f),
        new("arid-spires", [BiomeId.Desert, BiomeId.Badlands], 8f, 0.75f, 1.75f, 45f, 0.50f),
        new("hostile-columns", [BiomeId.AshWaste, BiomeId.Volcanic, BiomeId.Blightlands], 5.5f, 0.5f, 1.5f, 30f, 0.45f),
        new("forest-boulders", [BiomeId.TemperateForest, BiomeId.BorealForest, BiomeId.Rainforest], 14f, 0.75f, 1.25f, 60f, 0.55f),
        new("plains-rocks", [BiomeId.Grassland, BiomeId.Savanna, BiomeId.Shrubland], 11f, 0.5f, 1.25f, 50f, 0.60f),
        new("shore-rocks", [BiomeId.Beach, BiomeId.RockyShore, BiomeId.SaltMarsh, BiomeId.Marsh], 10f, 0.5f, 1f, 30f, 0.60f),
        new("forest-trees", [BiomeId.TemperateForest, BiomeId.BorealForest, BiomeId.Rainforest], 4.5f, 0.5f, 0.75f, 40f, 0.42f),
        new("plains-trees", [BiomeId.Grassland, BiomeId.Savanna], 8f, 0.5f, 0.75f, 35f, 0.68f),
    ];

    var clock = Stopwatch.StartNew();
    var baseBlocked = new bool[count];
    var playableBefore = new bool[count];
    var reserved = new bool[count];
    for (int index = 0; index < count; index++)
    {
        int x = index % width, y = index / width;
        baseBlocked[index] = !Biomes.Get(tiles[index].Biome).IsPassable;
        playableBefore[index] = gameplay.Regions.RegionAt(x, y) != 0;
        reserved[index] = gameplay.ReservationAt(x, y) != GameplayReservation.None;
    }
    var blockerDistance = Chebyshev(baseBlocked, width, height, edgeBlocks: true);
    var reservedDistance = Chebyshev(reserved, width, height, edgeBlocks: false);
    long prepareMs = clock.ElapsedMilliseconds;

    var obstacle = new bool[count];
    var placed = new List<(string Rule, int X, int Y, float Radius)>();
    var perRule = new Dictionary<string, int>();
    int candidates = 0, rejectedGap = 0, rejectedReservation = 0, rejectedNeighbour = 0;
    for (int ruleIndex = 0; ruleIndex < rules.Length; ruleIndex++)
    {
        var rule = rules[ruleIndex];
        uint salt = (uint)(ruleIndex + 1) * 0x9E3779B1u;
        int cells = (int)MathF.Ceiling(width * tileSize / rule.Spacing);
        for (int cellY = 0; cellY < cells; cellY++)
            for (int cellX = 0; cellX < cells; cellX++)
            {
                // One jittered candidate per world-space cell: position, size and acceptance come only from hashes of
                // (world seed, rule, cell), never from a shared random stream or from the raster resolution.
                float worldX = (cellX + 0.15f + 0.7f * Hash01(worldSeed ^ salt, (uint)cellX, (uint)cellY)) * rule.Spacing;
                float worldY = (cellY + 0.15f + 0.7f * Hash01(worldSeed ^ salt ^ 0xA511E9B3u, (uint)cellX, (uint)cellY)) * rule.Spacing;
                int x = (int)(worldX / tileSize), y = (int)(worldY / tileSize);
                if ((uint)x >= (uint)width || (uint)y >= (uint)height) continue;
                int index = y * width + x;
                if (!playableBefore[index] || Array.IndexOf(rule.Biomes, tiles[index].Biome) < 0) continue;
                if (PatchNoise(worldX / rule.PatchWavelength, worldY / rule.PatchWavelength, worldSeed ^ salt) < rule.PatchThreshold) continue;
                candidates++;
                float radius = rule.MinimumRadius + (rule.MaximumRadius - rule.MinimumRadius) *
                    Hash01(worldSeed ^ salt ^ 0x68E31DA4u, (uint)cellX, (uint)cellY);
                if (Math.Max(0f, blockerDistance[index] - 0.5f) * tileSize < radius + minimumGap) { rejectedGap++; continue; }
                if (Math.Max(0f, reservedDistance[index] - 0.5f) * tileSize < radius + reservationMargin) { rejectedReservation++; continue; }
                int reach = (int)MathF.Ceiling((radius + minimumGap) / tileSize) + 1;
                bool crowded = false;
                for (int dy = -reach; dy <= reach && !crowded; dy++)
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if ((uint)nx >= (uint)width || (uint)ny >= (uint)height || !obstacle[ny * width + nx]) continue;
                        if (MathF.Sqrt(dx * dx + dy * dy) * tileSize <= radius + minimumGap + tileSize) { crowded = true; break; }
                    }
                if (crowded) { rejectedNeighbour++; continue; }
                int cellsRadius = (int)MathF.Ceiling(radius / tileSize);
                for (int dy = -cellsRadius; dy <= cellsRadius; dy++)
                    for (int dx = -cellsRadius; dx <= cellsRadius; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if ((uint)nx >= (uint)width || (uint)ny >= (uint)height) continue;
                        if (MathF.Sqrt(dx * dx + dy * dy) * tileSize <= radius) obstacle[ny * width + nx] = true;
                    }
                placed.Add((rule.Name, x, y, radius));
                perRule[rule.Name] = perRule.GetValueOrDefault(rule.Name) + 1;
            }
    }
    long placeMs = clock.ElapsedMilliseconds - prepareMs;

    // Validation, with no knowledge of how the obstacles were placed.
    var blockedAfter = new bool[count];
    long obstacleTiles = 0, onReserved = 0;
    for (int index = 0; index < count; index++)
    {
        blockedAfter[index] = baseBlocked[index] || obstacle[index];
        if (obstacle[index]) { obstacleTiles++; if (reserved[index]) onReserved++; }
    }
    var clearanceAfter = Chebyshev(blockedAfter, width, height, edgeBlocks: true);
    long validateStart = clock.ElapsedMilliseconds;
    Console.WriteLine($"Rules: {rules.Length}; minimum gap {minimumGap} units; reservation margin {reservationMargin} units; tile {tileSize} units");
    Console.WriteLine($"Candidates in matching biome patches: {candidates}; placed {placed.Count}; rejected: too close to water/edge {rejectedGap}, " +
        $"too close to a reserved footprint {rejectedReservation}, too close to another obstacle {rejectedNeighbour}");
    foreach (var pair in perRule.OrderByDescending(pair => pair.Value)) Console.WriteLine($"  {pair.Key,-18} {pair.Value,6}");
    long playableCount = playableBefore.LongCount(value => value);
    Console.WriteLine($"Obstacle tiles: {obstacleTiles} = {100.0 * obstacleTiles / playableCount:0.00}% of playable tiles; obstacle tiles on reserved footprints: {onReserved}");
    double screens = playableCount * tileSize * tileSize / (74.7 * 42.0);
    Console.WriteLine($"Playable area is about {screens:0} screens (74.7x42 units); that is {placed.Count / screens:0.0} blocking obstacles per screen on average");

    foreach (float radius in new[] { 1f, 0.35f })
    {
        var entry = gameplay.Entry;
        var reached = Flood(clearanceAfter, width, height, entry.X, entry.Y, radius, tileSize);
        long stillOccupiable = 0, orphaned = 0, lost = 0;
        for (int index = 0; index < count; index++)
        {
            if (!playableBefore[index]) continue;
            bool occupiable = Math.Max(0f, clearanceAfter[index] - 0.5f) * tileSize >= radius;
            if (!occupiable) { lost++; continue; }
            stillOccupiable++;
            if (!reached[index]) orphaned++;
        }
        Console.WriteLine($"Actor radius {radius}: {stillOccupiable} previously playable tiles still fit the actor, {lost} no longer do " +
            $"({100.0 * lost / playableCount:0.00}%), {orphaned} are cut off from the entry");
    }

    int brokenRouteSteps = 0, routeTiles = 0;
    float routeRadius = Math.Max(gameplay.Profile.MinimumRouteWidth, gameplay.Profile.ArenaExitWidth) / 2f;
    var routes = gameplay.Routes.Select(route => route.Tiles).Concat(gameplay.RoadNetwork?.Roads.Select(road => road.Route.Tiles) ?? []);
    foreach (var route in routes)
        foreach (var position in route)
        {
            routeTiles++;
            if (Math.Max(0f, clearanceAfter[position.Y * width + position.X] - 0.5f) * tileSize < routeRadius) brokenRouteSteps++;
        }
    Console.WriteLine($"Road centreline tiles checked at radius {routeRadius}: {routeTiles}; below clearance after placement: {brokenRouteSteps}");
    int blockedAnchors = 0, anchors = 0;
    foreach (var encounter in gameplay.Encounters)
        foreach (var spawn in encounter.SpawnPoints)
        {
            anchors++;
            if (Math.Max(0f, clearanceAfter[spawn.Y * width + spawn.X] - 0.5f) * tileSize < encounter.ActorRadius) blockedAnchors++;
        }
    Console.WriteLine($"Encounter spawn points: {anchors}; obstructed after placement: {blockedAnchors}");

    var before = new List<float>();
    var after = new List<float>();
    for (int y = 0; y < height; y += 3)
        for (int x = 0; x < width; x += 3)
        {
            int index = y * width + x;
            if (!playableBefore[index] || obstacle[index]) continue;
            before.Add(Math.Max(0f, blockerDistance[index] - 0.5f) * tileSize);
            after.Add(Math.Max(0f, clearanceAfter[index] - 0.5f) * tileSize);
        }
    before.Sort();
    after.Sort();
    Console.WriteLine($"Distance to nearest blocker, world units (median / p90): before {before[before.Count / 2]:0.0} / {before[before.Count * 9 / 10]:0.0}; " +
        $"after {after[after.Count / 2]:0.0} / {after[after.Count * 9 / 10]:0.0}");
    Console.WriteLine($"Timing: distance fields {prepareMs} ms, placement {placeMs} ms, validation {clock.ElapsedMilliseconds - validateStart} ms (single thread)");
    Console.WriteLine($"Sparse records: {placed.Count} x 8 bytes = {placed.Count * 8 / 1024.0:0.0} KiB before compression");

    static ushort[] Chebyshev(bool[] blocked, int width, int height, bool edgeBlocks)
    {
        var distance = new ushort[blocked.Length];
        const int Far = ushort.MaxValue - 1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                if (blocked[index]) continue;
                int best = edgeBlocks ? Math.Min(Math.Min(x + 1, width - x), Math.Min(y + 1, height - y)) : Far;
                if (x > 0) best = Math.Min(best, distance[index - 1] + 1);
                if (y > 0)
                {
                    best = Math.Min(best, distance[index - width] + 1);
                    if (x > 0) best = Math.Min(best, distance[index - width - 1] + 1);
                    if (x + 1 < width) best = Math.Min(best, distance[index - width + 1] + 1);
                }
                distance[index] = (ushort)Math.Min(best, Far);
            }
        for (int y = height - 1; y >= 0; y--)
            for (int x = width - 1; x >= 0; x--)
            {
                int index = y * width + x;
                int best = distance[index];
                if (best == 0) continue;
                if (x + 1 < width) best = Math.Min(best, distance[index + 1] + 1);
                if (y + 1 < height)
                {
                    best = Math.Min(best, distance[index + width] + 1);
                    if (x > 0) best = Math.Min(best, distance[index + width - 1] + 1);
                    if (x + 1 < width) best = Math.Min(best, distance[index + width + 1] + 1);
                }
                distance[index] = (ushort)best;
            }
        return distance;
    }

    static bool[] Flood(ushort[] clearance, int width, int height, int startX, int startY, float radius, float tileSize)
    {
        var reached = new bool[clearance.Length];
        bool Fits(int index) => Math.Max(0f, clearance[index] - 0.5f) * tileSize >= radius;
        int start = startY * width + startX;
        if (!Fits(start)) return reached;
        var frontier = new Queue<int>();
        reached[start] = true;
        frontier.Enqueue(start);
        while (frontier.TryDequeue(out int current))
        {
            int x = current % width, y = current / width;
            if (x > 0) Visit(current - 1);
            if (x + 1 < width) Visit(current + 1);
            if (y > 0) Visit(current - width);
            if (y + 1 < height) Visit(current + width);
        }
        return reached;

        void Visit(int index)
        {
            if (reached[index] || !Fits(index)) return;
            reached[index] = true;
            frontier.Enqueue(index);
        }
    }

    static uint Hash(uint a, uint b, uint c)
    {
        unchecked
        {
            uint value = a * 0x9E3779B1u ^ b * 0x85EBCA77u ^ c * 0xC2B2AE3Du ^ 0x27D4EB2Fu;
            value = (value ^ (value >> 16)) * 0x7FEB352Du;
            value = (value ^ (value >> 15)) * 0x846CA68Bu;
            return value ^ (value >> 16);
        }
    }

    static float Hash01(uint a, uint b, uint c) => (Hash(a, b, c) >> 8) * (1f / 16777216f);

    // Two octaves of hashed value noise in world units: only integer hashing, + and *, so every runtime agrees.
    static float PatchNoise(float x, float y, uint seed) => Value(x, y, seed) * 0.65f + Value(x * 2.3f + 17.1f, y * 2.3f - 9.4f, seed ^ 0x51ED270Bu) * 0.35f;

    static float Value(float x, float y, uint seed)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        float a = Hash01((uint)x0, (uint)y0, seed), b = Hash01((uint)(x0 + 1), (uint)y0, seed);
        float c = Hash01((uint)x0, (uint)(y0 + 1), seed), d = Hash01((uint)(x0 + 1), (uint)(y0 + 1), seed);
        float top = a + (b - a) * fx, bottom = c + (d - c) * fx;
        return top + (bottom - top) * fy;
    }
}

internal sealed record Rule(string Name, BiomeId[] Biomes, float Spacing, float MinimumRadius, float MaximumRadius, float PatchWavelength, float PatchThreshold);
