using System.Diagnostics;

namespace ProceduralWorld.Core.World.Gameplay;

internal sealed class GameplayConstructionProfile
{
    private readonly Dictionary<string, (long Ticks, int Calls)> _measurements = [];

    public IDisposable Measure(string stage) => new Measurement(this, stage, Stopwatch.GetTimestamp());

    public IReadOnlyList<GenerationStageTiming> Snapshot() => _measurements.Select(entry =>
        new GenerationStageTiming(entry.Key, entry.Value.Calls, entry.Value.Ticks * 1000d / Stopwatch.Frequency)).ToArray();

    private sealed class Measurement(GameplayConstructionProfile owner, string stage, long start) : IDisposable
    {
        public void Dispose()
        {
            var elapsed = Stopwatch.GetTimestamp() - start;
            (long ticks, int calls) = owner._measurements.GetValueOrDefault(stage);
            owner._measurements[stage] = (ticks + elapsed, calls + 1);
        }
    }
}
