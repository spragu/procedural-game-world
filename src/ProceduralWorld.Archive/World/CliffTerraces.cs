using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.World;

/// <summary>Vertical units are measured against the same scale as the exported elevation layer.</summary>
public sealed record CliffTerraces
{
    public float ElevationScale { get; init; } = 40f;
    public float StepHeight { get; init; } = 2.5f;
    public float BlockingGrade { get; init; } = .8f;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpenPasses { get; init; }

    internal void Validate()
    {
        if (!float.IsFinite(ElevationScale) || ElevationScale <= 0)
            throw new ArgumentOutOfRangeException(nameof(ElevationScale));
        if (!float.IsFinite(StepHeight) || StepHeight / ElevationScale < 1f / ushort.MaxValue || StepHeight > ElevationScale)
            throw new ArgumentOutOfRangeException(nameof(StepHeight));
        if (!float.IsFinite(BlockingGrade) || BlockingGrade <= 0)
            throw new ArgumentOutOfRangeException(nameof(BlockingGrade));
    }

    internal static bool IsTerraceBiome(BiomeId biome) =>
        biome is BiomeId.AlpineMeadow or BiomeId.RockyMountain or BiomeId.SnowPeak or BiomeId.Badlands;
}
