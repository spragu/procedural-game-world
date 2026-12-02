using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.World;

public sealed record WorldGenerationExecutionOptions
{
    public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;
    internal IReadOnlyList<ScatterRule>? ObstacleRules { get; init; }

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxDegreeOfParallelism, 1);
    }
}

public readonly record struct GenerationPassTiming(string Pass, long Milliseconds);

public readonly record struct GenerationStageTiming(string Stage, int Calls, double Milliseconds);

public readonly record struct WorldGenerationProgress(string Pass, int CompletedPasses, int TotalPasses);

public sealed class WorldGenerationResult
{
    internal WorldGenerationResult(
        WorldMap map,
        List<GenerationPassTiming> timings,
        TimeSpan elapsed,
        int maxDegreeOfParallelism,
        GameplayWorld? gameplay = null,
        WorldHydrology? hydrology = null,
        List<GenerationPassVersion>? generationPasses = null,
        TerrainTraversalRules? traversalRules = null)
    {
        Map = map;
        Timings = timings.AsReadOnly();
        Elapsed = elapsed;
        MaxDegreeOfParallelism = maxDegreeOfParallelism;
        Gameplay = gameplay;
        Hydrology = hydrology;
        GenerationPasses = generationPasses?.AsReadOnly();
        TraversalRules = traversalRules ?? gameplay?.Traversal.Rules ?? TerrainTraversalRules.Current;
    }

    public WorldMap Map { get; }

    public GameplayWorld? Gameplay { get; }

    public WorldHydrology? Hydrology { get; }

    public IReadOnlyList<GenerationPassTiming> Timings { get; }
    public IReadOnlyList<GenerationStageTiming> GameplayConstructionTimings { get; internal init; } = [];
    public IReadOnlyList<GenerationPassVersion>? GenerationPasses { get; }
    internal TerrainTraversalRules TraversalRules { get; }
    internal WorldArchiveCatalogues? ArchiveCatalogues { get; init; }
    internal WorldArchiveCatalogueSnapshot? ArchiveCatalogueSnapshot { get; init; }

    public TimeSpan Elapsed { get; }

    public int MaxDegreeOfParallelism { get; }
}
