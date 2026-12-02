namespace ProceduralWorld.Core.Archive;

public sealed record WorldArchiveReadOptions
{
    /// <summary>Checks individual chunk digests. Full archive reads always check the content hash.</summary>
    public bool ValidateChecksums { get; init; } = true;
    public long MaxTotalUncompressedBytes { get; init; } = 1024L * 1024L * 1024L; // 1 GiB safety limit
}
