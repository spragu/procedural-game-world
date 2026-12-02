using System.Text.Json.Serialization;
using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Archive;

/// <summary>
/// Root manifest describing a packaged .pworld world archive.
/// </summary>
public sealed class WorldArchiveManifest
{
    public const int LegacySchemaVersion = 1;
    public const int CurrentSchemaVersion = 2;
    public const int CurrentExporterVersion = 2;
    internal const string CollisionEntryName = "collision.bin";

    public int SchemaVersion { get; set; } = LegacySchemaVersion;
    public int ExporterVersion { get; set; } = CurrentExporterVersion;
    public int GeneratorVersion { get; set; } = WorldFormatVersions.Generator;
    public int? GameplayLayoutVersion { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<GenerationPassVersion>? GenerationPasses { get; set; }
    public int FingerprintFormatVersion { get; set; } = WorldFingerprint.LegacyFormatVersion;
    public string Fingerprint { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CollisionSha256 { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldArchiveCatalogues? Catalogues { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CatalogueSha256 { get; set; }

    public WorldArchiveDimensions Dimensions { get; set; } = new();
    public WorldArchiveLayers Layers { get; set; } = new();
    public WorldGenerationOptions Options { get; set; } = new();

    public List<WorldArchiveChunkInfo> Chunks { get; set; } = [];
}

public sealed class WorldArchiveDimensions
{
    public int Width { get; set; }
    public int Height { get; set; }
    public float WorldExtent { get; set; } = 1024f;
    public float? WorldWidth { get; set; }
    public float? WorldHeight { get; set; }
    public float TileSize { get; set; } = 2f;
    public float HeightScale { get; set; } = 40f;
    public float SeaLevel { get; set; } = 0.42f;
    public int ChunkSize { get; set; } = 128;
    public int ChunksX { get; set; }
    public int ChunksY { get; set; }
}

public sealed class WorldArchiveLayers
{
    public bool HasTerrain { get; set; } = true;
    public bool HasGameplay { get; set; }
    public bool HasHydrology { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RuntimeOnly { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? GameplayReservationBytes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WorldArchivePlane>? TerrainPlanes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WorldArchivePlane>? GameplayPlanes { get; set; }
}

public sealed class WorldArchiveChunkInfo
{
    public int IndexX { get; set; }
    public int IndexY { get; set; }
    public int TileX { get; set; }
    public int TileY { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    public string TerrainEntry { get; set; } = string.Empty;
    public long TerrainBytes { get; set; }
    public string TerrainSha256 { get; set; } = string.Empty;

    public string? GameplayEntry { get; set; }
    public long? GameplayBytes { get; set; }
    public string? GameplaySha256 { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldArchiveObjectEntry? Objects { get; set; }
}
