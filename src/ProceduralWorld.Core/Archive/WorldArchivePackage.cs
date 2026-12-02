using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.Archive;

public sealed class WorldArchivePackage
{
    private readonly IReadOnlyDictionary<(int X, int Y), WorldArchiveChunk> _chunks;

    public WorldArchiveManifest Manifest { get; }
    public WorldMap Map { get; }
    public GameplayWorld? Gameplay { get; }
    public GameplayMetadataDto? RuntimeGameplay { get; internal init; }
    internal ReadOnlyMemory<WorldTileCollision> RuntimeCollision { get; init; }
    public WorldParcelPlan? ParcelPlan { get; internal init; }
    public WorldHydrology? Hydrology { get; }
    public WorldArchiveCatalogueSnapshot? CatalogueSnapshot { get; internal init; }
    internal TerrainTraversalRules TraversalRules { get; init; } = TerrainTraversalRules.Legacy;

    public IReadOnlyDictionary<(int X, int Y), WorldArchiveChunk> Chunks => _chunks;

    public WorldArchivePackage(
        WorldArchiveManifest manifest,
        WorldMap map,
        GameplayWorld? gameplay,
        WorldHydrology? hydrology,
        IReadOnlyDictionary<(int X, int Y), WorldArchiveChunk> chunks)
    {
        Manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        Map = map ?? throw new ArgumentNullException(nameof(map));
        Gameplay = gameplay;
        Hydrology = hydrology;
        _chunks = chunks ?? throw new ArgumentNullException(nameof(chunks));
    }

    public WorldArchiveChunk? GetChunk(int chunkX, int chunkY) =>
        _chunks.TryGetValue((chunkX, chunkY), out var chunk) ? chunk : null;

    public WorldGenerationResult ToGenerationResult() => new(
        Map,
        [],
        TimeSpan.Zero,
        Environment.ProcessorCount,
        Gameplay,
        Hydrology,
        Manifest.GenerationPasses?.ToList(),
        TraversalRules)
    {
        ArchiveCatalogues = Manifest.Catalogues,
        ArchiveCatalogueSnapshot = CatalogueSnapshot,
    };

    public bool VerifyIntegrity(out string? error)
    {
        if (!WorldFingerprint.SupportsFormat(Manifest.FingerprintFormatVersion))
        {
            error = $"Unsupported world fingerprint format {Manifest.FingerprintFormatVersion}.";
            return false;
        }

        string currentFingerprint = WorldFingerprint.ComputeForFormat(Map, Manifest.FingerprintFormatVersion);
        if (!string.Equals(currentFingerprint, Manifest.Fingerprint, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Fingerprint mismatch: expected '{Manifest.Fingerprint}', computed '{currentFingerprint}'.";
            return false;
        }

        if (Map.Width != Manifest.Dimensions.Width || Map.Height != Manifest.Dimensions.Height)
        {
            error = $"Dimension mismatch: map is {Map.Width}x{Map.Height}, manifest says {Manifest.Dimensions.Width}x{Manifest.Dimensions.Height}.";
            return false;
        }

        if (Manifest.Layers.HasGameplay && Gameplay is null && RuntimeGameplay is null)
        {
            error = "Manifest indicates gameplay layer, but gameplay world is null.";
            return false;
        }

        if (Manifest.Layers.HasHydrology && Hydrology is null)
        {
            error = "Manifest indicates hydrology layer, but hydrology is null.";
            return false;
        }

        if (Manifest.CollisionSha256 is { } expected)
        {
            var collision = Gameplay is { } gameplay ? gameplay.Collision : RuntimeCollision.Span;
            if (collision.Length != Map.TileCount || !string.Equals(
                Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(collision))), expected, StringComparison.OrdinalIgnoreCase))
            {
                error = "Archive collision plane checksum mismatch.";
                return false;
            }
        }

        error = null;
        return true;
    }
}
