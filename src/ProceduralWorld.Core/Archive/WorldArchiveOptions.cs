using System.IO.Compression;

namespace ProceduralWorld.Core.Archive;

public readonly record struct WorldArchiveExportProgress(string Phase, int CompletedChunks, int TotalChunks);

public sealed record WorldArchiveExportOptions
{
    public int ChunkSize { get; init; } = 128;
    public float HeightScale { get; init; } = 40f;
    public bool IncludeGameplay { get; init; } = true;
    public bool IncludeHydrology { get; init; } = true;
    public CompressionLevel CompressionLevel { get; init; } = CompressionLevel.Optimal;

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ChunkSize, 16);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ChunkSize, 2048);
        if (!float.IsFinite(HeightScale) || HeightScale <= 0f)
            throw new ArgumentOutOfRangeException(nameof(HeightScale), "HeightScale must be a positive finite float.");
    }
}

public sealed record WorldArchiveReadOptions
{
    /// <summary>Checks individual chunk digests. Full archive reads always check the content hash.</summary>
    public bool ValidateChecksums { get; init; } = true;
    public bool LoadAllChunks { get; init; } = true;
    public long MaxTotalUncompressedBytes { get; init; } = 1024L * 1024L * 1024L; // 1 GiB safety limit
}
