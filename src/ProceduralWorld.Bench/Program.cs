using System.Diagnostics;
using System.Runtime.InteropServices;
using ProceduralWorld.Bench;
using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Hydrology;

bool isExport = args.Contains("--export");
bool isArchiveQuality = args is ["--quality-archive", _];
bool isCurator = args is ["--curate", ..];
bool isRecipeQuality = args is ["--quality-recipe", _] or ["--quality-recipe", _, "--quick"];
if (!isExport && !isArchiveQuality && !isCurator && !isRecipeQuality && args.Any(argument => argument is not ("--quick" or "--help" or "--gameplay" or "--quality" or "--largest" or "--cliff-passes")))
{
    Console.Error.WriteLine("Usage: ProceduralWorld.Bench [--quick] [--gameplay] [--quality] [--largest] [--export <path>] [--help]");
    return 1;
}

if (args.Contains("--help"))
{
    Console.WriteLine("Usage: ProceduralWorld.Bench [--quick] [--gameplay] [--quality] [--largest] [--export [path]]");
    Console.WriteLine("Default: four map sizes, three fixed seeds, three measured runs after warm-up.");
    Console.WriteLine("--quick: 512x320, two fixed seeds, two measured runs after warm-up.");
    Console.WriteLine("--gameplay: include terrain construction, routes, regions, and gameplay rendering.");
    Console.WriteLine("--quality: measure accepted/rejected gameplay layouts for 100 seeds per shape at 512x320; --quick uses 10 seeds.");
    Console.WriteLine("--cliff-passes: run the quality sweep with terraces and passes enabled.");
    Console.WriteLine("--quality-recipe <recipe.json> [--quick]: run the same quality sweep over one recipe's layout.");
    Console.WriteLine("--quality-archive <path>: measure the crossing spacing of a saved world.");
    Console.WriteLine("--curate <recipe.json> <output directory> [comma-separated seeds]: rank two or more worlds and write a contact sheet.");
    Console.WriteLine("--largest: benchmark only 4096x4096; combine with --quick for two seeds and two repetitions.");
    Console.WriteLine("--export [path]: export a generated world to a .pworld archive file (default: world.pworld).");
    Console.WriteLine("--schema 1|2: select the archive schema when exporting (default: 1).");
    Console.WriteLine("  --recipe <file>: generate from a reviewed recipe instead of individual world options.");
    Console.WriteLine("  --epoch-draft <file>: write proposed landings and required bosses for the exported registry map.");
    Console.WriteLine("  Export options: --seed <int>, --world-size <WxH in world units> --tile-size <units>, --size <WxH tiles>, --shape <Shape>, --chunk <int>, --height-scale <float>, --no-gameplay, --no-hydro.");
    return 0;
}

bool quick = args.Contains("--quick");
bool gameplay = args.Contains("--gameplay");
int repetitions = quick ? 2 : 3;
int[] seeds = quick ? [1337, 42] : [1337, 42, 8128];
int[][] sizes = args.Contains("--largest") ? [[4096, 4096]] : quick ? [[512, 320]] :
[
    [512, 320],
    [1024, 1024],
    [2048, 2048],
    [4096, 4096],
];

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

if (isCurator)
{
    try { return WorldCurator.Run(args, cancellation.Token); }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return 130; }
    catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException or IOException or
        InvalidDataException or System.Text.Json.JsonException)
    {
        Console.Error.WriteLine(exception.Message);
        return 1;
    }
}

if (isExport)
{
    try { return ExportWorld(args, cancellation.Token); }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
    {
        Console.Error.WriteLine("Export cancelled.");
        return 130;
    }
    catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException or System.Text.Json.JsonException)
    {
        Console.Error.WriteLine(exception.Message);
        return 1;
    }
}

if (args.Contains("--quality") || isRecipeQuality)
{
    try
    {
        var recipe = isRecipeQuality ? WorldRecipe.Read(args[1]) : null;
        return QualitySweep(quick ? 10 : 100, args.Contains("--cliff-passes"), cancellation.Token, recipe);
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
    {
        Console.Error.WriteLine("Quality sweep cancelled.");
        return 130;
    }
    catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException or System.Text.Json.JsonException)
    {
        Console.Error.WriteLine(exception.Message);
        return 1;
    }
}

if (isArchiveQuality)
{
    try
    {
        var archive = WorldArchiveReader.ReadFromFile(args[1], cancellationToken: cancellation.Token);
        if (!archive.VerifyIntegrity(out string? error))
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        var spacing = archive.Gameplay?.Quality.CrossingSpacing ??
            CrossingSpacingReport.Measure(archive.Map, archive.Manifest.Dimensions.TileSize, cancellation.Token);
        Console.WriteLine(DescribeCrossingSpacing(spacing));
        return 0;
    }
    catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException)
    {
        Console.Error.WriteLine(exception.Message);
        return 1;
    }
}

Console.WriteLine($"{RuntimeInformation.FrameworkDescription}; {RuntimeInformation.OSArchitecture}; cores: {Environment.ProcessorCount}");
Console.WriteLine($"Generator v{WorldGenerator.AlgorithmVersion}; fingerprint v{WorldFingerprint.FormatVersion}; median of {repetitions} runs after one warm-up per size.");
Console.WriteLine("Allocated MiB = total managed allocation during generation, including workers; not peak or retained memory.");
Console.WriteLine($"{"Size",-12}{"Seed",8}{"Generate ms",14}{"Overview ms",14}{"Allocated MiB",16}{"Workers",9}");
Console.WriteLine(new string('-', 73));

try
{
    foreach (var size in sizes)
    {
        var options = new WorldGenerationOptions { Width = size[0], Height = size[1], Gameplay = gameplay ? new GameplayProfile() : null };
        Measure(options, cancellation.Token);

        foreach (int seed in seeds)
        {
            var samples = new BenchmarkSample[repetitions];
            for (int iteration = 0; iteration < repetitions; iteration++)
                samples[iteration] = Measure(options with { Seed = seed }, cancellation.Token);

            if (samples.Any(sample => sample.Fingerprint != samples[0].Fingerprint))
                throw new InvalidOperationException($"Non-reproducible world for seed {seed} at {options.Width}x{options.Height}.");

            Console.WriteLine(
                $"{options.Width + "x" + options.Height,-12}{seed,8}" +
                $"{Median(samples.Select(sample => sample.GenerationMs)),14:F1}" +
                $"{Median(samples.Select(sample => sample.OverviewMs)),14:F1}" +
                $"{Median(samples.Select(sample => sample.AllocatedBytes / (1024.0 * 1024.0))),16:F2}" +
                $"{samples[0].Workers,9}");

            Console.WriteLine("  Pass medians: " + string.Join(", ", samples[0].Timings.Select(timing =>
                $"{timing.Pass} {Median(samples.Select(sample => (double)sample.Timings.Single(pass => pass.Pass == timing.Pass).Milliseconds)):F1} ms")));
            Console.WriteLine($"  SHA-256: {samples[0].Fingerprint}");
            if (samples[0].Hydrology is { } water)
                Console.WriteLine($"  Hydrology: {water.Headwaters.Count} headwaters, {water.Mouths.Count} mouths, " +
                    $"{water.Confluences.Count} confluences, {water.Lakes.Count} lakes, {water.BreachedBasins} breached basins; " +
                    $"{water.RiverTiles} river tiles, {water.StreamTiles} stream tiles, {water.LakeTiles} lake tiles, {water.OceanTiles} ocean tiles; " +
                    $"largest lake {water.Lakes.Select(lake => lake.TileCount).DefaultIfEmpty().Max()} tiles, " +
                    $"largest river catchment {water.LargestCatchmentTiles} tiles.");
            if (samples[0].Quality is { } quality)
            {
                Console.WriteLine($"  Gameplay: {quality.RegionCount} regions, {quality.CrossingCount} crossings; " +
                    $"connected {100.0 * quality.PlayableTiles / quality.WalkableTiles:F1}% of walkable land; " +
                    $"route clearance {quality.MinimumRouteClearance:F1}, arena clearance {quality.ArenaClearance:F1} world units; " +
                    $"{quality.PlacementAttempts} placement attempts, {quality.RouteRepairCrossings} route repairs; " +
                    $"{quality.ProgressionLandmarks} landmarks, endgame danger {quality.EndgameDanger:F3}, " +
                    $"distance to center {quality.EndgameDistanceToCenter:F1}, main route {quality.MainRouteLength:F1} world units; " +
                    $"{quality.OptionalSites} optional sites ({quality.PublicEventSites} events, {quality.DungeonEntrances} entrances), " +
                    $"{quality.EncounterLocations} encounter locations, {quality.SpawnPoints} spawn points; " +
                    $"{quality.CoastalLandings} coastal landings, {quality.RegionalRoads} network roads, " +
                    $"regional circuit {quality.RegionalLoopLength:F1} units, approach travel ratio {quality.ApproachTravelRatio:F2}.");
                if (quality.CrossingSpacing is { } spacing) Console.WriteLine($"  {DescribeCrossingSpacing(spacing)}");
            }
        }
    }
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("Benchmark cancelled.");
    return 130;
}

return 0;

static string DescribeCrossingSpacing(CrossingSpacingReport report)
{
    string distances = report.MedianDistance is { } median
        ? $"median {median:0.##}, p90 {report.NinetiethPercentileDistance:0.##}, longest {report.LongestDistance:0.##} units"
        : "no measured distances";
    return $"Crossing spacing: {distances}; {report.RiverTilesWithoutCrossing}/{report.RiverTiles} river tiles without a crossing ({report.ShareWithoutCrossing:P1}).";
}

static BenchmarkSample Measure(WorldGenerationOptions options, CancellationToken cancellationToken)
{
    cancellationToken.ThrowIfCancellationRequested();
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    long before = GC.GetTotalAllocatedBytes(precise: true);

    var result = WorldGenerator.GenerateDetailed(options, cancellationToken: cancellationToken);
    long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

    var clock = Stopwatch.StartNew();
    var pixels = WorldRenderer.RenderRgba(result.Map, new RenderOptions
    {
        Region = RenderRegion.Overview(result.Map),
        View = result.Gameplay is null ? MapView.Biome : MapView.Gameplay,
        Gameplay = result.Gameplay,
    });
    clock.Stop();

    string fingerprint = WorldFingerprint.Compute(result.Map, cancellationToken);
    GC.KeepAlive(pixels);
    return new BenchmarkSample(result.Elapsed.TotalMilliseconds, clock.Elapsed.TotalMilliseconds,
        allocated, result.MaxDegreeOfParallelism, result.Timings, fingerprint, result.Gameplay?.Quality, result.Hydrology);
}

static int QualitySweep(int seedCount, bool cliffPasses, CancellationToken cancellationToken, WorldRecipe? recipe)
{
    const int minimumAcceptancePercent = 95;
    const int minimumLandmarks = 3;
    var profile = recipe is null ? new GameplayProfile() : recipe.Options.Gameplay ??
        throw new InvalidDataException("The quality sweep requires a recipe with gameplay enabled.");
    float requiredRouteClearance = Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f;
    float requiredArenaClearance = profile.ArenaCoverTemplate is null ? profile.ArenaRadius + profile.PlayerRadius : requiredRouteClearance;
    bool passed = true;
    var terraces = cliffPasses ? new CliffTerraces { OpenPasses = true } : null;
    var sweepOptions = recipe?.Options;
    Console.WriteLine(recipe is null
        ? $"Gameplay layout v{GameplayWorld.LayoutVersion}; terraces and passes {(cliffPasses ? "on" : "off")}; default profile at 512x320; seeds 0..{seedCount - 1}."
        : $"{recipe.LayoutArchetype} layout v{recipe.GameplayLayoutVersion}; {sweepOptions!.Width}x{sweepOptions.Height}; seeds 0..{seedCount - 1}.");
    Console.WriteLine("Rejected seeds are reported, never silently replaced. Connected share is measured over walkable land.");
    foreach (ContinentShape shape in sweepOptions is null ? Enum.GetValues<ContinentShape>() : [sweepOptions.Shape])
    {
        var accepted = new List<GameplayQualityReport>();
        var failures = new List<(int Seed, string Reason)>();
        for (int seed = 0; seed < seedCount; seed++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = recipe is null
                    ? WorldGenerator.GenerateDetailed(new() { Seed = seed, Shape = shape, Gameplay = profile, Terraces = terraces },
                        cancellationToken: cancellationToken)
                    : (recipe with { Options = sweepOptions! with { Seed = seed }, OriginalSource = null }).Generate(cancellationToken);
                accepted.Add(result.Gameplay!.Quality);
            }
            catch (GameplayGenerationException exception)
            {
                failures.Add((seed, exception.Message));
            }
        }
        Console.WriteLine($"{shape}: accepted {accepted.Count}/{seedCount} ({100.0 * accepted.Count / seedCount:F1}%); rejected {failures.Count}.");
        if (100 * accepted.Count < minimumAcceptancePercent * seedCount)
        {
            Console.Error.WriteLine($"  {shape} failed the {minimumAcceptancePercent}% seed acceptance threshold.");
            passed = false;
        }
        if (accepted.Count > 0)
        {
            float routeClearance = accepted.Min(report => report.MinimumRouteClearance);
            float arenaClearance = accepted.Min(report => report.ArenaClearance);
            int landmarks = accepted.Min(report => report.ProgressionLandmarks);
            int landings = accepted.Min(report => report.CoastalLandings);
            Console.WriteLine($"  Connected land median {Median(accepted.Select(report => 100.0 * report.PlayableTiles / report.WalkableTiles)):F1}%; " +
                $"minimum route clearance {routeClearance:F1}; " +
                $"minimum arena clearance {arenaClearance:F1}; " +
                $"worlds with crossings {accepted.Count(report => report.CrossingCount > 0)}/{accepted.Count}; " +
                $"median placement attempts {Median(accepted.Select(report => (double)report.PlacementAttempts)):F1}; " +
                $"route repairs {accepted.Sum(report => report.RouteRepairCrossings)}; " +
                $"minimum landmarks {landmarks}; " +
                $"median endgame danger {Median(accepted.Select(report => (double)report.EndgameDanger)):F3}; " +
                $"median/max center distance {Median(accepted.Select(report => (double)report.EndgameDistanceToCenter)):F1}/{accepted.Max(report => report.EndgameDistanceToCenter):F1}; " +
                $"optional sites median/min {Median(accepted.Select(report => (double)report.OptionalSites)):F1}/{accepted.Min(report => report.OptionalSites)}; " +
                $"events median {Median(accepted.Select(report => (double)report.PublicEventSites)):F1}; " +
                $"entrances median {Median(accepted.Select(report => (double)report.DungeonEntrances)):F1}; " +
                $"encounters median {Median(accepted.Select(report => (double)report.EncounterLocations)):F1}; " +
                $"minimum landings {landings}, " +
                $"minimum circuit {accepted.Min(report => report.RegionalLoopLength):F1} units, " +
                $"maximum approach ratio {accepted.Max(report => report.ApproachTravelRatio):F2}.");
            var spacing = accepted.Select(report => report.CrossingSpacing).OfType<CrossingSpacingReport>().ToArray();
            int riverTiles = spacing.Sum(report => report.RiverTiles);
            if (riverTiles > 0)
            {
                var withCrossings = spacing.Where(report => report.MedianDistance.HasValue).ToArray();
                string distances = withCrossings.Length == 0 ? "no measured distances" :
                    $"median of world medians {Median(withCrossings.Select(report => (double)report.MedianDistance!.Value)):0.##}, " +
                    $"median of world p90s {Median(withCrossings.Select(report => (double)report.NinetiethPercentileDistance!.Value)):0.##}, " +
                    $"longest {withCrossings.Max(report => report.LongestDistance):0.##} units";
                int withoutCrossing = spacing.Sum(report => report.RiverTilesWithoutCrossing);
                Console.WriteLine($"  Crossing spacing: {distances}; {withoutCrossing / (double)riverTiles:P1} of river tiles without a crossing.");
            }
            if (!(routeClearance >= requiredRouteClearance && arenaClearance >= requiredArenaClearance &&
                  landmarks >= minimumLandmarks && landings >= profile.CoastalLandingCount))
            {
                Console.Error.WriteLine($"  {shape} failed an accepted-world threshold. " +
                    $"Required minimums are {requiredRouteClearance:F2} units of route clearance, " +
                    $"{requiredArenaClearance:F2} units of arena clearance, {minimumLandmarks} landmarks, " +
                    $"and {profile.CoastalLandingCount} landings.");
                passed = false;
            }
        }
        foreach (var failure in failures.Take(5)) Console.WriteLine($"  Rejected seed {failure.Seed}: {failure.Reason}");
        if (failures.Count > 5) Console.WriteLine($"  Additional rejected seeds: {string.Join(", ", failures.Skip(5).Select(failure => failure.Seed))}");
    }
    return passed ? 0 : 1;
}

static double Median(IEnumerable<double> values)
{
    var sorted = values.Order().ToArray();
    int middle = sorted.Length / 2;
    return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2.0 : sorted[middle];
}

static int ExportWorld(string[] args, CancellationToken cancellationToken)
{
    string exportPath = "world.pworld";
    int exportIndex = Array.IndexOf(args, "--export");
    if (exportIndex >= 0 && exportIndex + 1 < args.Length && !args[exportIndex + 1].StartsWith("--", StringComparison.Ordinal))
        exportPath = args[exportIndex + 1];

    int epochIndex = Array.IndexOf(args, "--epoch-draft");
    string? epochPath = null;
    if (epochIndex >= 0)
    {
        if (epochIndex + 1 >= args.Length || args[epochIndex + 1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException("Use --epoch-draft <file> to name the generated draft.");
        epochPath = args[epochIndex + 1];
        if (Path.GetFullPath(epochPath).Equals(Path.GetFullPath(exportPath), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The epoch draft and world archive must use distinct files.");
    }

    int schema = WorldArchiveManifest.LegacySchemaVersion;
    int schemaIndex = Array.IndexOf(args, "--schema");
    if (schemaIndex >= 0 && (schemaIndex + 1 >= args.Length || !int.TryParse(args[schemaIndex + 1], out schema) ||
        schema is not (WorldArchiveManifest.LegacySchemaVersion or WorldArchiveManifest.CurrentSchemaVersion)))
    {
        Console.Error.WriteLine("--schema must be 1 or 2.");
        return 1;
    }

    int seed = 1337;
    int seedIndex = Array.IndexOf(args, "--seed");
    if (seedIndex >= 0 && seedIndex + 1 < args.Length && int.TryParse(args[seedIndex + 1], out int parsedSeed))
        seed = parsedSeed;

    int width = 512;
    int height = 320;
    int sizeIndex = Array.IndexOf(args, "--size");
    if (sizeIndex >= 0 && sizeIndex + 1 < args.Length)
    {
        string[] parts = args[sizeIndex + 1].Split('x', 'X');
        if (parts.Length == 2 && int.TryParse(parts[0], out int w) && int.TryParse(parts[1], out int h))
        {
            width = w;
            height = h;
        }
    }

    WorldSize? worldSize = null;
    int worldSizeIndex = Array.IndexOf(args, "--world-size");
    int tileSizeIndex = Array.IndexOf(args, "--tile-size");
    if (worldSizeIndex >= 0 || tileSizeIndex >= 0)
    {
        if (sizeIndex >= 0 || worldSizeIndex < 0 || tileSizeIndex < 0 ||
            worldSizeIndex + 1 >= args.Length || tileSizeIndex + 1 >= args.Length)
        {
            Console.Error.WriteLine("Use --world-size <WxH> with --tile-size <units>. Use --size separately for legacy raster sizes.");
            return 1;
        }

        string[] parts = args[worldSizeIndex + 1].Split('x', 'X');
        if (parts.Length != 2 ||
            !float.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out float worldWidth) ||
            !float.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out float worldHeight) ||
            !float.TryParse(args[tileSizeIndex + 1], System.Globalization.CultureInfo.InvariantCulture, out float tileSize))
        {
            Console.Error.WriteLine("--world-size must be two numbers in WxH format and --tile-size must be a number.");
            return 1;
        }
        worldSize = new WorldSize(worldWidth, worldHeight, tileSize);
    }

    var shape = ContinentShape.Continent;
    int shapeIndex = Array.IndexOf(args, "--shape");
    if (shapeIndex >= 0 && shapeIndex + 1 < args.Length && Enum.TryParse<ContinentShape>(args[shapeIndex + 1], true, out var parsedShape))
        shape = parsedShape;

    int chunkSize = 128;
    int chunkIndex = Array.IndexOf(args, "--chunk");
    if (chunkIndex >= 0 && chunkIndex + 1 < args.Length && int.TryParse(args[chunkIndex + 1], out int parsedChunk))
        chunkSize = parsedChunk;

    float heightScale = 40f;
    int hsIndex = Array.IndexOf(args, "--height-scale");
    if (hsIndex >= 0 && hsIndex + 1 < args.Length && float.TryParse(args[hsIndex + 1], out float parsedHs))
        heightScale = parsedHs;

    bool includeGameplay = !args.Contains("--no-gameplay");
    bool includeHydro = !args.Contains("--no-hydro");

    int recipeIndex = Array.IndexOf(args, "--recipe");
    if (recipeIndex >= 0 && (recipeIndex + 1 >= args.Length || args[recipeIndex + 1].StartsWith("--", StringComparison.Ordinal) ||
        args.Any(argument => argument is "--seed" or "--size" or "--world-size" or "--tile-size" or "--shape" or "--no-gameplay" or "--no-hydro")))
    {
        Console.Error.WriteLine("Use --recipe <file> without individual world generation options.");
        return 1;
    }
    var recipe = recipeIndex >= 0 ? WorldRecipe.Read(args[recipeIndex + 1]) : null;
    var options = recipe?.Options ?? new WorldGenerationOptions
    {
        Seed = seed,
        Width = width,
        Height = height,
        Size = worldSize,
        Shape = shape,
        RiverCount = includeHydro ? 42 : 0,
        Gameplay = includeGameplay ? new GameplayProfile() : null,
    };

    Console.WriteLine($"Generating world (seed {options.Seed}, {options.Shape}, {options.Width}x{options.Height} tiles)...");
    var stopwatch = Stopwatch.StartNew();
    var result = recipe is null
        ? WorldGenerator.GenerateDetailed(options, cancellationToken: cancellationToken)
        : recipe.Generate(cancellationToken);
    stopwatch.Stop();
    Console.WriteLine($"Generation finished in {stopwatch.ElapsedMilliseconds} ms.");

    Console.WriteLine($"Writing archive to '{exportPath}' (chunk size {chunkSize}, height scale {heightScale})...");
    var exportOptions = new WorldArchiveExportOptions
    {
        SchemaVersion = schema,
        ChunkSize = chunkSize,
        HeightScale = heightScale,
        IncludeGameplay = result.Gameplay is not null,
        IncludeHydrology = result.Hydrology is not null,
    };

    WorldArchiveWriter.WriteToFile(result, exportPath, exportOptions, cancellationToken);
    var fileInfo = new FileInfo(exportPath);
    Console.WriteLine($"Archive written successfully: {fileInfo.Length / 1024.0:F1} KB ({fileInfo.FullName})");

    var package = WorldArchiveReader.ReadFromFile(exportPath, cancellationToken: cancellationToken);
    if (!package.VerifyIntegrity(out string? error))
    {
        Console.Error.WriteLine($"Verification failed: {error}");
        return 1;
    }

    Console.WriteLine("Verification: PASS");
    Console.WriteLine($"Fingerprint: {package.Manifest.Fingerprint}");
    Console.WriteLine($"ContentHash: {package.Manifest.ContentHash}");
    Console.WriteLine($"Chunks: {package.Manifest.Chunks.Count} ({package.Manifest.Dimensions.ChunksX}x{package.Manifest.Dimensions.ChunksY})");
    if (epochPath is not null)
    {
        var draft = WorldEpochDraft.ReadArchive(exportPath, cancellationToken);
        draft.Write(epochPath);
        Console.WriteLine($"Epoch draft written with {draft.Landings.Count} landings and {draft.Bosses.Count} required bosses.");
    }
    return 0;
}

sealed record BenchmarkSample(
    double GenerationMs,
    double OverviewMs,
    long AllocatedBytes,
    int Workers,
    IReadOnlyList<GenerationPassTiming> Timings,
    string Fingerprint,
    GameplayQualityReport? Quality,
    WorldHydrology? Hydrology);
