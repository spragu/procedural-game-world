using System.IO.Compression;

namespace ProceduralWorld.Core.Archive;

public readonly record struct WorldArchiveExportProgress(string Phase, int CompletedChunks, int TotalChunks);

public sealed record WorldArchiveExportOptions
{
    public int SchemaVersion { get; init; } = WorldArchiveManifest.LegacySchemaVersion;
    public int ChunkSize { get; init; } = 128;
    public float HeightScale { get; init; } = 40f;
    public bool IncludeGameplay { get; init; } = true;
    public bool IncludeHydrology { get; init; } = true;
    public bool RuntimeOnly { get; init; }
    public (int Target, int Minimum)? ParcelAreas { get; init; }
    public bool UsePlanarLayers { get; init; }
    public CompressionLevel CompressionLevel { get; init; } = CompressionLevel.Optimal;

    public void Validate()
    {
        if (SchemaVersion is not (WorldArchiveManifest.LegacySchemaVersion or WorldArchiveManifest.CurrentSchemaVersion))
            throw new ArgumentOutOfRangeException(nameof(SchemaVersion));
        ArgumentOutOfRangeException.ThrowIfLessThan(ChunkSize, 16);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ChunkSize, 2048);
        if (!float.IsFinite(HeightScale) || HeightScale <= 0f)
            throw new ArgumentOutOfRangeException(nameof(HeightScale), "HeightScale must be a positive finite float.");
    }
}
