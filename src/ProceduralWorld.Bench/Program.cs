using System.Diagnostics;
using System.Runtime.InteropServices;
using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Hydrology;

if (args.Contains("--help"))
{
    Console.WriteLine("Usage: ProceduralWorld.Bench [--quick] [--gameplay] [--largest]");
    Console.WriteLine("Default: four map sizes, three fixed seeds, three measured runs after warm-up.");
    Console.WriteLine("--quick: 512x320, two fixed seeds, two measured runs after warm-up.");
    Console.WriteLine("--gameplay: include terrain construction, routes, regions, and gameplay rendering.");
    Console.WriteLine("--largest: benchmark only 4096x4096.");
    return 0;
}
if (args.Any(argument => argument is not ("--quick" or "--gameplay" or "--largest")))
{
    Console.Error.WriteLine("Usage: ProceduralWorld.Bench [--quick] [--gameplay] [--largest]");
    return 2;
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

static double Median(IEnumerable<double> values)
{
    var sorted = values.Order().ToArray();
    int middle = sorted.Length / 2;
    return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2.0 : sorted[middle];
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
