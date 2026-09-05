using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldGenerationExecutionTests
{
    private static readonly string[] Passes =
        ["mask", "elevation", "sea level", "slope+shore", "temperature", "moisture", "hydrology", "danger", "classify"];

    [Fact]
    public void DetailedGenerationReportsOrderedPassesWithoutChangingTerrain()
    {
        var reports = new List<WorldGenerationProgress>();
        var options = new WorldGenerationOptions { Width = 64, Height = 40 };
        var result = WorldGenerator.GenerateDetailed(options, progress: new InlineProgress(reports.Add));

        Assert.Equal(Passes, result.Timings.Select(timing => timing.Pass));
        Assert.Equal(18, reports.Count);
        for (int pass = 0; pass < Passes.Length; pass++)
        {
            Assert.Equal(new WorldGenerationProgress(Passes[pass], pass, 9), reports[pass * 2]);
            Assert.Equal(new WorldGenerationProgress(Passes[pass], pass + 1, 9), reports[pass * 2 + 1]);
        }
        Assert.All(result.Timings, timing => Assert.True(timing.Milliseconds >= 0));
        Assert.True(result.Elapsed.TotalMilliseconds >= result.Timings.Sum(timing => timing.Milliseconds));
        Assert.Equal(1, result.MaxDegreeOfParallelism);
        Assert.Equal("3ABC86A3FD1849CBAD564888283154CE283E3A2EAD5C52B821953BF2198B718C", WorldFingerprint.Compute(result.Map));
    }

    [MultiCoreFact]
    public void SerialAndParallelExecutionProduceIdenticalWorlds()
    {
        foreach (ContinentShape shape in Enum.GetValues<ContinentShape>())
        {
            var options = new WorldGenerationOptions { Width = 256, Height = 256, Shape = shape };
            var serial = WorldGenerator.GenerateDetailed(options, new WorldGenerationExecutionOptions { MaxDegreeOfParallelism = 1 });
            var parallel = WorldGenerator.GenerateDetailed(options, new WorldGenerationExecutionOptions { MaxDegreeOfParallelism = 2 });

            Assert.Equal(1, serial.MaxDegreeOfParallelism);
            Assert.Equal(2, parallel.MaxDegreeOfParallelism);
            Assert.Equal(serial.Map.Tiles.ToArray(), parallel.Map.Tiles.ToArray());
            Assert.Equal(WorldFingerprint.Compute(serial.Map), WorldFingerprint.Compute(parallel.Map));
        }
    }

    [Fact]
    public void PreCancelledRequestProducesNoProgress()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var reports = new List<WorldGenerationProgress>();

        var exception = Assert.Throws<OperationCanceledException>(() => WorldGenerator.GenerateDetailed(
            new WorldGenerationOptions { Width = 4096, Height = 4096 },
            progress: new InlineProgress(reports.Add), cancellationToken: cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Empty(reports);
    }

    [Theory]
    [InlineData("mask")]
    [InlineData("elevation")]
    [InlineData("sea level")]
    [InlineData("slope+shore")]
    [InlineData("temperature")]
    [InlineData("moisture")]
    [InlineData("hydrology")]
    [InlineData("danger")]
    [InlineData("classify")]
    public void CancellationAtEachPassDoesNotPublishPartialWorldOrPoisonRetry(string cancelAt)
    {
        using var cancellation = new CancellationTokenSource();
        var reports = new List<WorldGenerationProgress>();
        var options = new WorldGenerationOptions { Width = 64, Height = 40 };
        var progress = new InlineProgress(report =>
        {
            reports.Add(report);
            if (report.Pass == cancelAt) cancellation.Cancel();
        });

        var exception = Assert.Throws<OperationCanceledException>(() =>
            WorldGenerator.GenerateDetailed(options, progress: progress, cancellationToken: cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(cancelAt, reports[^1].Pass);
        Assert.Equal(Array.IndexOf(Passes, cancelAt), reports[^1].CompletedPasses);
        var retry = WorldGenerator.GenerateDetailed(options);
        Assert.Equal("3ABC86A3FD1849CBAD564888283154CE283E3A2EAD5C52B821953BF2198B718C", WorldFingerprint.Compute(retry.Map));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void InvalidExecutionSettingsFailBeforeReportingProgress(int maxDegree)
    {
        var reports = new List<WorldGenerationProgress>();

        Assert.Throws<ArgumentOutOfRangeException>(() => WorldGenerator.GenerateDetailed(
            new WorldGenerationOptions(),
            new WorldGenerationExecutionOptions { MaxDegreeOfParallelism = maxDegree },
            new InlineProgress(reports.Add)));

        Assert.Empty(reports);
    }

    [Fact]
    public async Task ConcurrentRequestsKeepIndependentMapsAndDiagnostics()
    {
        var firstReports = new List<WorldGenerationProgress>();
        var secondReports = new List<WorldGenerationProgress>();
        var options = new WorldGenerationOptions { Width = 64, Height = 40 };
        var execution = new WorldGenerationExecutionOptions { MaxDegreeOfParallelism = 1 };

        var results = await Task.WhenAll(
            Task.Run(() => WorldGenerator.GenerateDetailed(options, execution, new InlineProgress(firstReports.Add))),
            Task.Run(() => WorldGenerator.GenerateDetailed(options with { Seed = 42 }, execution, new InlineProgress(secondReports.Add))));

        Assert.NotSame(results[0].Timings, results[1].Timings);
        Assert.Equal(18, firstReports.Count);
        Assert.Equal(18, secondReports.Count);
        Assert.NotEqual(WorldFingerprint.Compute(results[0].Map), WorldFingerprint.Compute(results[1].Map));
        Assert.Equal("3ABC86A3FD1849CBAD564888283154CE283E3A2EAD5C52B821953BF2198B718C", WorldFingerprint.Compute(results[0].Map));
    }

    private sealed class InlineProgress(Action<WorldGenerationProgress> report) : IProgress<WorldGenerationProgress>
    {
        public void Report(WorldGenerationProgress value) => report(value);
    }
}