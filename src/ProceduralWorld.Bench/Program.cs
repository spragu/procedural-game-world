using System.Diagnostics;
using System.Runtime.InteropServices;
using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;

if (args.Any(argument => argument is not ("--quick" or "--help")))
{
    Console.Error.WriteLine("Usage: ProceduralWorld.Bench [--quick] [--help]");
    return 1;
}

if (args.Contains("--help"))
{
    Console.WriteLine("Usage: ProceduralWorld.Bench [--quick]");
    Console.WriteLine("Default: four map sizes, three fixed seeds, three measured runs after warm-up.");
    Console.WriteLine("--quick: 512x320, two fixed seeds, two measured runs after warm-up.");
    return 0;
}

bool quick = args.Contains("--quick");
int repetitions = quick ? 2 : 3;
int[] seeds = quick ? [1337, 42] : [1337, 42, 8128];
int[][] sizes = quick ? [[512, 320]] :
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
        var options = new WorldGenerationOptions { Width = size[0], Height = size[1] };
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
        }
    }
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("Benchmark cancelled.");
    return 130;
}

return 0;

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
    });
    clock.Stop();

    string fingerprint = WorldFingerprint.Compute(result.Map, cancellationToken);
    GC.KeepAlive(pixels);
    return new BenchmarkSample(result.Elapsed.TotalMilliseconds, clock.Elapsed.TotalMilliseconds,
        allocated, result.MaxDegreeOfParallelism, result.Timings, fingerprint);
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
    string Fingerprint);
