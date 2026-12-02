using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.Archive;

public static class WorldArchiveDataReader
{
    // The smallest supported chunk size allows 65,536 records in a 4096-square raster.
    private const long MaximumManifestBytes = 64L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Reads the manifest; use <see cref="Read"/> to verify the complete archive.</summary>
    public static WorldArchiveManifest ReadManifest(ZipArchiveEntry entry) => ParseManifest(ReadManifestBytes(entry));

    /// <summary>Reads the compact schema 2 manifest input with its content hash blanked and numeric tokens intact.</summary>
    public static byte[] ReadCanonicalSchemaTwoManifest(ZipArchiveEntry entry)
    {
        byte[] bytes = ReadManifestBytes(entry);
        if (ParseManifest(bytes).SchemaVersion != WorldArchiveManifest.CurrentSchemaVersion)
            throw new InvalidDataException("Canonical manifest input requires archive schema 2.");
        return WorldArchiveManifestContract.CanonicalManifest(bytes);
    }

    private static byte[] ReadManifestBytes(ZipArchiveEntry entry)
    {
        if (entry is null) throw new ArgumentNullException(nameof(entry));
        if (entry.Length is < 1 or > MaximumManifestBytes)
            throw new InvalidDataException("World archive manifest size is out of bounds.");
        return ReadEntryBytes(entry);
    }

    private static WorldArchiveManifest ParseManifest(byte[] bytes)
    {
        var reader = new Utf8JsonReader(bytes);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            throw new InvalidDataException("Archive manifest must contain an object.");

        int? schemaVersion = null;
        bool hasOptions = false;
        bool canonicalOptions = false;
        bool canonicalVersion = false;
        bool hasFingerprintFormat = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            string name = reader.GetString()!;
            if (!reader.Read())
                throw new InvalidDataException($"Archive manifest property '{name}' has no value.");
            if (name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase))
            {
                if (schemaVersion is not null || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int version))
                    throw new InvalidDataException("Archive manifest contains an invalid schema version.");
                schemaVersion = version;
                canonicalVersion = name == "schemaVersion";
            }
            else if (name.Equals("options", StringComparison.OrdinalIgnoreCase))
            {
                if (hasOptions)
                    throw new InvalidDataException("Archive manifest contains duplicate options.");
                hasOptions = true;
                canonicalOptions = name == "options";
            }
            else if (name == "fingerprintFormatVersion")
            {
                hasFingerprintFormat = true;
            }
            reader.Skip();
        }

        bool schemaTwo = schemaVersion == WorldArchiveManifest.CurrentSchemaVersion;
        if (schemaTwo)
        {
            if (!canonicalVersion)
                throw new InvalidDataException("Archive schemaVersion must use its declared spelling.");
            if (!canonicalOptions)
                throw new InvalidDataException("Archive option 'options' is required.");
            if (!hasFingerprintFormat)
                throw new InvalidDataException("Archive fingerprint format is required.");
        }

        return JsonSerializer.Deserialize<WorldArchiveManifest>(bytes,
            schemaTwo ? WorldArchiveManifestContract.SchemaTwoJson : JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize 'manifest.json'.");
    }

    public static WorldArchiveData ReadFromFile(
        string filePath,
        WorldArchiveReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("Expected an archive path.", nameof(filePath));
        if (!File.Exists(filePath))
            throw new FileNotFoundException("World archive file not found.", filePath);

        using var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(fileStream, options, cancellationToken);
    }

    public static WorldArchiveData Read(
        Stream inputStream,
        WorldArchiveReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (inputStream is null) throw new ArgumentNullException(nameof(inputStream));
        using var zip = new ZipArchive(inputStream, ZipArchiveMode.Read, leaveOpen: true);
        return Read(zip, options, cancellationToken);
    }

    public static WorldArchiveData Read(ZipArchive archive, WorldArchiveReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (archive is null) throw new ArgumentNullException(nameof(archive));
        options ??= new WorldArchiveReadOptions();
        if (options.MaxTotalUncompressedBytes <= 0) throw new ArgumentOutOfRangeException(nameof(options));
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            return ReadArchive(archive, options, cancellationToken);
        }
        catch (Exception exception) when (exception is JsonException or EndOfStreamException or OverflowException or ArgumentException or FormatException)
        {
            throw new InvalidDataException("World archive contains malformed data.", exception);
        }
    }

    private static WorldArchiveData ReadArchive(
        ZipArchive zip, WorldArchiveReadOptions options, CancellationToken cancellationToken)
    {
        using var contentHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var entries = ValidateEntries(zip, options.MaxTotalUncompressedBytes, cancellationToken);
        var manifestEntry = entries.GetValueOrDefault("manifest.json")
            ?? throw new InvalidDataException("World archive does not contain 'manifest.json'.");
        byte[] manifestBytes = ReadManifestBytes(manifestEntry);
        var manifest = ParseManifest(manifestBytes);

        if (manifest.SchemaVersion > WorldArchiveManifest.CurrentSchemaVersion)
            throw new NotSupportedException($"Archive schema version {manifest.SchemaVersion} is newer than supported version {WorldArchiveManifest.CurrentSchemaVersion}.");
        bool schemaTwo = manifest.SchemaVersion == WorldArchiveManifest.CurrentSchemaVersion;

        var layers = manifest.Layers ?? throw new InvalidDataException("Archive manifest is missing terrain layout data.");
        int gameplayTileSize = GetGameplayTileSize(layers);
        var dims = ValidateDimensions(manifest.Dimensions);
        var terrainLayout = WorldArchivePlaneLayout.Terrain(dims, layers.TerrainPlanes, layers.RuntimeOnly);
        var gameplayLayout = WorldArchivePlaneLayout.Gameplay(dims, layers.GameplayPlanes, gameplayTileSize);
        ValidateLayout(manifest, entries, dims, gameplayTileSize, terrainLayout, gameplayLayout, cancellationToken);
        var biomeIndices = manifest.Catalogues?.ReadBiomeIndices();
        var traversalRules = ReadTraversalRules(entries.GetValueOrDefault(TerrainTraversalRules.ArchiveEntryName));
        var catalogueSnapshot = entries.TryGetValue(WorldArchiveCatalogueSnapshot.EntryName, out var catalogueEntry)
            ? ReadCatalogueSnapshot(manifest, catalogueEntry, traversalRules) : null;
        var objectDefinitions = manifest.Chunks.Any(chunk => chunk.Objects is not null)
            ? catalogueSnapshot!.IndexObstacles(manifest.Catalogues!)
            : null;

        var scale = new WorldScale(dims.TileSize, dims.Width * dims.TileSize, dims.Height * dims.TileSize);
        if (manifest.FingerprintFormatVersion == WorldFingerprint.PhysicalScaleFormatVersion &&
            (dims.WorldWidth != scale.Width || dims.WorldHeight != scale.Height ||
             dims.WorldExtent != Math.Max(scale.Width, scale.Height)))
        {
            throw new InvalidDataException("Physical world dimensions do not match the raster and tile size.");
        }

        int expectedTileCount = dims.Width * dims.Height;
        var mapTiles = new WorldTile[expectedTileCount];
        var loadedChunks = new Dictionary<(int X, int Y), WorldArchiveChunk>(manifest.Chunks.Count);
        foreach (var chunkInfo in manifest.Chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = ReadChunkInternal(zip, chunkInfo, gameplayTileSize, options.ValidateChecksums, biomeIndices,
                terrainLayout, gameplayLayout, dims, objectDefinitions, contentHash);
            loadedChunks[(chunk.IndexX, chunk.IndexY)] = chunk;

            for (int row = 0; row < chunk.Height; row++)
            {
                int worldOffset = (chunk.TileY + row) * dims.Width + chunk.TileX;
                chunk.Tiles.AsSpan(row * chunk.Width, chunk.Width).CopyTo(mapTiles.AsSpan(worldOffset, chunk.Width));
            }
        }

        // The content hash covers the chunk digests and the raw metadata bytes
        // in the archive's declared order, including legacy JSON line endings.
        var gameplayDto = manifest.Layers.HasGameplay
            ? ReadMetadata<GameplayMetadataDto>(entries["metadata/gameplay.json"], contentHash)
            : null;
        var hydrology = manifest.Layers.HasHydrology
            ? ReadMetadata<WorldHydrology>(entries["metadata/hydrology.json"], contentHash)
            : null;
        byte[] payloadDigest = contentHash.GetHashAndReset();
        string actualContentHash = schemaTwo
            ? WorldArchiveManifestContract.ReadSchemaTwoHash(manifest, payloadDigest, manifestBytes)
            : WorldArchiveHash.Hex(payloadDigest);
        if (!string.Equals(actualContentHash, manifest.ContentHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Archive content hash mismatch: expected {manifest.ContentHash}, actual {actualContentHash}.");

        // 3. Reconstruct WorldMap
        var map = new WorldMap(
            manifest.Options,
            mapTiles,
            manifest.GeneratorVersion,
            manifest.FingerprintFormatVersion,
            manifest.GameplayLayoutVersion ?? WorldFingerprint.LegacyGameplayLayoutVersion,
            scale);
        if (schemaTwo && (!WorldFingerprint.SupportsFormat(manifest.FingerprintFormatVersion) ||
            !string.Equals(WorldFingerprint.Compute(map, cancellationToken), manifest.Fingerprint, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Archive terrain fingerprint or its format does not match the manifest.");

        if (gameplayDto is not null &&
            (gameplayDto.ConnectedAreas is null || gameplayDto.Regions is null || gameplayDto.Routes is null ||
             gameplayDto.Landmark is null || gameplayDto.Landmarks is null || gameplayDto.Crossings is null ||
             gameplayDto.Sites is null || gameplayDto.Encounters is null || gameplayDto.Quality is null))
            throw new InvalidDataException("Archive gameplay metadata contains missing records.");

        if (gameplayDto?.ParcelPlan is { } plan)
        {
            if (!schemaTwo) throw new InvalidDataException("Generated parcels require schema 2.");
            plan.Decode(dims.Width, dims.Height, cancellationToken);
        }

        var collision = ReadCollisionPlane(manifest, entries, expectedTileCount, cancellationToken);
        var objectPlacements = new List<WorldArchivePlacedObject>();
        if (objectDefinitions is not null)
            WorldArchiveObjects.RequireMatchingCollision(map, collision,
                loadedChunks.Values.SelectMany(chunk => chunk.Objects), objectDefinitions, cancellationToken, objectPlacements);
        return new WorldArchiveData(manifest, map, gameplayDto, hydrology, loadedChunks, traversalRules, catalogueSnapshot,
            collision, objectPlacements.AsReadOnly());
    }

    public static TerrainTraversalRules ReadTraversalRules(ZipArchiveEntry? entry)
    {
        if (entry is null) return TerrainTraversalRules.Legacy;
        if (entry.Length is < 1 or > TerrainTraversalRules.MaximumArchiveBytes)
            throw new InvalidDataException("Archive traversal table size is out of bounds.");
        try
        {
            return TerrainTraversalRules.Read(ReadEntryBytes(entry));
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Archive traversal table contains malformed JSON.", exception);
        }
    }

    private static WorldArchiveCatalogueSnapshot ReadCatalogueSnapshot(
        WorldArchiveManifest manifest, ZipArchiveEntry entry, TerrainTraversalRules traversal)
    {
        byte[] bytes = ReadEntryBytes(entry);
        if (!string.Equals(WorldArchiveHash.Sha256(bytes), manifest.CatalogueSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Archive catalogue snapshot checksum mismatch.");
        var snapshot = JsonSerializer.Deserialize<WorldArchiveCatalogueSnapshot>(bytes, JsonOptions)
            ?? throw new InvalidDataException("Archive catalogue snapshot is empty.");
        snapshot.Validate(manifest.Catalogues, traversal);
        return snapshot;
    }

    internal static Dictionary<string, ZipArchiveEntry> ValidateEntries(
        ZipArchive zip, long maximumExpandedBytes, CancellationToken cancellationToken)
    {
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        long totalBytes = 0;
        foreach (var entry in zip.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateSafeZipEntryPath(entry.FullName);
            if (!entries.TryAdd(entry.FullName, entry))
                throw new InvalidDataException($"Archive entry '{entry.FullName}' is duplicated.");
            if (entry.Length < 0 || entry.Length > maximumExpandedBytes - totalBytes)
                throw new InvalidDataException("Archive entries exceed the total uncompressed size allowance.");
            totalBytes += entry.Length;
        }
        return entries;
    }

    private static void ValidateLayout(WorldArchiveManifest manifest,
        Dictionary<string, ZipArchiveEntry> entries, WorldArchiveDimensions dims, int gameplayTileSize,
        WorldArchivePlaneLayout? terrainLayout, WorldArchivePlaneLayout? gameplayLayout, CancellationToken cancellationToken)
    {
        if (manifest.SchemaVersion <= 0 || manifest.Options is null || manifest.Chunks is null ||
            manifest.Layers is not { HasTerrain: true })
            throw new InvalidDataException("Archive manifest is missing terrain layout data.");
        if (manifest.Layers.HasGameplay && manifest.Options.Gameplay is null)
            throw new InvalidDataException("Archive gameplay layers require a gameplay profile.");
        bool schemaTwo = manifest.SchemaVersion == WorldArchiveManifest.CurrentSchemaVersion;
        if (manifest.Layers.RuntimeOnly && (!schemaTwo || manifest.Layers.HasHydrology ||
            manifest.Layers.GameplayPlanes is not null || manifest.Layers.GameplayReservationBytes is not null))
            throw new InvalidDataException("The runtime archive profile requires schema 2 and excludes simulation planes.");
        bool fullGameplay = manifest.Layers.HasGameplay && !manifest.Layers.RuntimeOnly;
        if (schemaTwo)
        {
            manifest.Options.Validate();
            if (terrainLayout is null || fullGameplay != (gameplayLayout is not null) ||
                manifest.Catalogues is null || manifest.CatalogueSha256 is null)
                throw new InvalidDataException("Schema 2 requires named planes and a catalogue snapshot.");
        }

        if (manifest.Options.Width != dims.Width || manifest.Options.Height != dims.Height)
            throw new InvalidDataException("Archive options and terrain dimensions differ.");
        if (manifest.Chunks.Count != dims.ChunksX * dims.ChunksY)
            throw new InvalidDataException("Archive chunks do not provide complete terrain coverage.");

        var used = new HashSet<string>(StringComparer.Ordinal)
            { "manifest.json", "metadata/gameplay.json", "metadata/hydrology.json", WorldArchiveManifest.CollisionEntryName,
                TerrainTraversalRules.ArchiveEntryName, WorldArchiveCatalogueSnapshot.EntryName };
        var occupied = new bool[manifest.Chunks.Count];
        foreach (var chunk in manifest.Chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (chunk is null) throw new InvalidDataException("Archive contains a missing chunk record.");
            ValidateChunkRectangle(dims, chunk);
            int index = chunk.IndexY * dims.ChunksX + chunk.IndexX;
            if (occupied[index])
                throw new InvalidDataException($"Archive chunks overlap at ({chunk.IndexX}, {chunk.IndexY}).");
            occupied[index] = true;

            int tileCount = chunk.Width * chunk.Height;
            CheckPayload(chunk.TerrainEntry, chunk.TerrainBytes, terrainLayout?.ByteCount(chunk) ?? tileCount * WorldTile.CanonicalSize);
            if (fullGameplay)
                CheckPayload(chunk.GameplayEntry, chunk.GameplayBytes, gameplayLayout?.ByteCount(chunk) ?? tileCount * gameplayTileSize);
            else if (chunk.GameplayEntry is not null || manifest.Layers.RuntimeOnly &&
                (chunk.GameplayBytes is not null || chunk.GameplaySha256 is not null))
                throw new InvalidDataException("Archive contains an undeclared gameplay chunk.");
            if (chunk.Objects is { } objects)
            {
                if (!schemaTwo || manifest.CollisionSha256 is null || objects.Count < 1 || objects.Count > tileCount ||
                    string.IsNullOrWhiteSpace(objects.Sha256))
                    throw new InvalidDataException("Archive object records require bounded schema 2 chunks and a collision plane.");
                int objectBytes = objects.Count * WorldArchiveObjects.RecordSize;
                CheckPayload(objects.Path, objectBytes, objectBytes);
            }
        }

        if (manifest.Layers.HasGameplay) CheckMetadata("metadata/gameplay.json");
        if (manifest.Layers.HasHydrology) CheckMetadata("metadata/hydrology.json");
        if (schemaTwo &&
            (manifest.Layers.HasGameplay != entries.ContainsKey("metadata/gameplay.json") ||
             manifest.Layers.HasHydrology != entries.ContainsKey("metadata/hydrology.json") ||
             entries.Keys.Any(path => !used.Contains(path))))
            throw new InvalidDataException("Archive contains an undeclared payload.");
        if (entries.TryGetValue(WorldArchiveCatalogueSnapshot.EntryName, out var snapshot))
        {
            if (manifest.Catalogues is null || manifest.CatalogueSha256 is null ||
                snapshot.Length is < 1 or > WorldArchiveCatalogueSnapshot.MaximumArchiveBytes)
                throw new InvalidDataException("Archive catalogue snapshot needs a checksum, declared IDs and bounded size.");
        }
        else if (manifest.CatalogueSha256 is not null)
        {
            throw new InvalidDataException("Archive is missing its declared catalogue snapshot.");
        }
        if (entries.TryGetValue(WorldArchiveManifest.CollisionEntryName, out var collisionEntry))
        {
            if (!manifest.Layers.HasGameplay || manifest.CollisionSha256 is null || collisionEntry.Length != dims.Width * dims.Height)
                throw new InvalidDataException("Archive collision plane must have a digest, a gameplay layer, and one byte per tile.");
        }
        else if (manifest.CollisionSha256 is not null)
        {
            throw new InvalidDataException("Archive is missing its declared collision plane.");
        }

        void CheckPayload(string? path, long? declared, int expected)
        {
            if (path is null || !entries.TryGetValue(path, out var entry))
                throw new InvalidDataException($"Archive is missing chunk payload '{path}'.");
            if (!used.Add(path))
                throw new InvalidDataException($"Archive payload '{path}' is referenced more than once.");
            if (declared != expected || entry.Length != expected)
                throw new InvalidDataException($"Archive payload '{path}' does not match its declared chunk dimensions.");
        }

        void CheckMetadata(string path)
        {
            if (!entries.TryGetValue(path, out var entry) || entry.Length is < 1 or > int.MaxValue)
                throw new InvalidDataException($"Archive metadata '{path}' is missing or has an invalid size.");
        }
    }

    private static WorldArchiveDimensions ValidateDimensions(WorldArchiveDimensions? dims)
    {
        if (dims is null || dims.Width is < 1 or > 4096 || dims.Height is < 1 or > 4096 ||
            dims.ChunkSize is < 16 or > 2048 || !float.IsFinite(dims.TileSize) || dims.TileSize <= 0f ||
            !float.IsFinite(dims.Width * dims.TileSize) || !float.IsFinite(dims.Height * dims.TileSize) ||
            !float.IsFinite(dims.WorldExtent) || dims.WorldExtent <= 0f ||
            !float.IsFinite(dims.HeightScale) || dims.HeightScale <= 0f)
            throw new InvalidDataException("Archive world dimensions or tile size are out of bounds.");
        if (dims.ChunksX != (dims.Width + dims.ChunkSize - 1) / dims.ChunkSize ||
            dims.ChunksY != (dims.Height + dims.ChunkSize - 1) / dims.ChunkSize)
            throw new InvalidDataException("Archive chunk grid does not match the terrain dimensions.");
        return dims;
    }

    private static void ValidateChunkRectangle(WorldArchiveDimensions dims, WorldArchiveChunkInfo chunk)
    {
        if ((uint)chunk.IndexX >= (uint)dims.ChunksX || (uint)chunk.IndexY >= (uint)dims.ChunksY)
            throw new InvalidDataException("Archive chunk index is outside the chunk grid.");

        int expectedX = chunk.IndexX * dims.ChunkSize;
        int expectedY = chunk.IndexY * dims.ChunkSize;
        if (chunk.TileX != expectedX || chunk.TileY != expectedY ||
            chunk.Width != Math.Min(dims.ChunkSize, dims.Width - expectedX) ||
            chunk.Height != Math.Min(dims.ChunkSize, dims.Height - expectedY))
            throw new InvalidDataException($"Archive chunk ({chunk.IndexX}, {chunk.IndexY}) has invalid bounds.");
    }

    private static T ReadMetadata<T>(ZipArchiveEntry entry, IncrementalHash contentHash) where T : class
    {
        byte[] bytes = ReadEntryBytes(entry);
        contentHash.AppendData(bytes);
        return JsonSerializer.Deserialize<T>(bytes, JsonOptions)
            ?? throw new InvalidDataException($"Failed to deserialize '{entry.FullName}'.");
    }

    private static WorldTileCollision[]? ReadCollisionPlane(WorldArchiveManifest manifest,
        Dictionary<string, ZipArchiveEntry> entries, int tileCount, CancellationToken cancellationToken)
    {
        if (manifest.CollisionSha256 is null) return null;
        cancellationToken.ThrowIfCancellationRequested();
        var collision = new WorldTileCollision[tileCount];
        var bytes = MemoryMarshal.AsBytes(collision.AsSpan());
        ReadEntry(entries[WorldArchiveManifest.CollisionEntryName], bytes);
        if (!string.Equals(WorldArchiveHash.Sha256(bytes), manifest.CollisionSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Archive collision plane checksum mismatch.");
        return collision;
    }

    public static WorldArchiveChunk ReadChunk(
        ZipArchive archive,
        WorldArchiveManifest manifest,
        int chunkX,
        int chunkY,
        bool validateChecksum = true)
    {
        if (archive is null) throw new ArgumentNullException(nameof(archive));
        if (manifest is null) throw new ArgumentNullException(nameof(manifest));
        var dims = ValidateDimensions(manifest.Dimensions);

        var chunkInfo = manifest.Chunks?.FirstOrDefault(c => c is not null && c.IndexX == chunkX && c.IndexY == chunkY)
            ?? throw new ArgumentOutOfRangeException(nameof(chunkX), $"Chunk ({chunkX}, {chunkY}) not found in manifest.");

        ValidateChunkRectangle(dims, chunkInfo);
        ValidateSafeZipEntryPath(chunkInfo.TerrainEntry);
        if (chunkInfo.GameplayEntry is not null)
            ValidateSafeZipEntryPath(chunkInfo.GameplayEntry);

        int gameplayTileSize = GetGameplayTileSize(manifest.Layers);
        var biomeIndices = manifest.Catalogues?.ReadBiomeIndices();
        Dictionary<ushort, WorldArchiveObstacleDefinition>? objectDefinitions = null;
        if (chunkInfo.Objects is not null)
        {
            if (manifest.SchemaVersion != WorldArchiveManifest.CurrentSchemaVersion || manifest.CollisionSha256 is null)
                throw new InvalidDataException("Archive object records require schema 2 and a collision plane.");
            var entry = archive.GetEntry(WorldArchiveCatalogueSnapshot.EntryName)
                ?? throw new InvalidDataException("Archive object records require a catalogue snapshot.");
            if (entry.Length is < 1 or > WorldArchiveCatalogueSnapshot.MaximumArchiveBytes)
                throw new InvalidDataException("Archive catalogue snapshot size is out of bounds.");
            var traversal = ReadTraversalRules(archive.GetEntry(TerrainTraversalRules.ArchiveEntryName));
            objectDefinitions = ReadCatalogueSnapshot(manifest, entry, traversal).IndexObstacles(manifest.Catalogues!);
        }
        return ReadChunkInternal(archive, chunkInfo, gameplayTileSize, validateChecksum, biomeIndices,
            WorldArchivePlaneLayout.Terrain(dims, manifest.Layers?.TerrainPlanes, manifest.Layers?.RuntimeOnly == true),
            WorldArchivePlaneLayout.Gameplay(dims, manifest.Layers?.GameplayPlanes, gameplayTileSize), dims, objectDefinitions);
    }

    private static int GetGameplayTileSize(WorldArchiveLayers? layers)
    {
        int reservationBytes = layers?.GameplayReservationBytes ?? 1;
        if (reservationBytes is < 1 or > 2 || layers is { HasGameplay: false } &&
            (layers.GameplayReservationBytes is not null || layers.GameplayPlanes is not null))
            throw new InvalidDataException("Archive has an invalid gameplay reservation width.");
        return GameplayChunkData.ReservationOffset + reservationBytes;
    }

    private static WorldArchiveChunk ReadChunkInternal(
        ZipArchive zip,
        WorldArchiveChunkInfo info,
        int gameplayTileSize,
        bool validateChecksum,
        BiomeId?[]? biomeIndices,
        WorldArchivePlaneLayout? terrainLayout,
        WorldArchivePlaneLayout? gameplayLayout,
        WorldArchiveDimensions dims,
        IReadOnlyDictionary<ushort, WorldArchiveObstacleDefinition>? objectDefinitions,
        IncrementalHash? contentHash = null)
    {
        var terrainEntry = zip.GetEntry(info.TerrainEntry)
            ?? throw new InvalidDataException($"Missing chunk entry: '{info.TerrainEntry}'.");

        int tileCount = info.Width * info.Height;
        int expectedTerrainBytes = terrainLayout?.ByteCount(info) ?? tileCount * WorldTile.CanonicalSize;
        if (info.TerrainBytes != expectedTerrainBytes || terrainEntry.Length != expectedTerrainBytes)
            throw new InvalidDataException($"Chunk '{info.TerrainEntry}' uncompressed length ({terrainEntry.Length}) does not match expected ({expectedTerrainBytes}).");

        byte[] terrainBytes = ReadEntryBytes(terrainEntry);

        CheckChunkHash(info.TerrainEntry, terrainBytes, info.TerrainSha256, validateChecksum, contentHash);
        if (terrainLayout is not null) terrainBytes = terrainLayout.Decode(terrainBytes, info);

        var tiles = new WorldTile[tileCount];
        int offset = 0;
        for (int i = 0; i < tileCount; i++)
        {
            byte index = terrainBytes[offset];
            BiomeId? biome = biomeIndices is null ? BiomeCatalogue.FromLegacyIndex(index) : biomeIndices[index];
            if (!biome.HasValue)
                throw new InvalidDataException($"Chunk '{info.TerrainEntry}' contains an unknown terrain biome.");
            tiles[i] = WorldTile.ReadCanonical(terrainBytes.AsSpan(offset, WorldTile.CanonicalSize), biome.Value);
            offset += WorldTile.CanonicalSize;
        }

        GameplayChunkData? gameplayData = null;
        if (info.GameplayEntry is not null)
        {
            var gpEntry = zip.GetEntry(info.GameplayEntry)
                ?? throw new InvalidDataException($"Missing gameplay chunk entry: '{info.GameplayEntry}'.");

            int expectedGpBytes = gameplayLayout?.ByteCount(info) ?? tileCount * gameplayTileSize;
            if (info.GameplayBytes != expectedGpBytes || gpEntry.Length != expectedGpBytes)
                throw new InvalidDataException($"Gameplay chunk '{info.GameplayEntry}' length ({gpEntry.Length}) does not match expected ({expectedGpBytes}).");

            byte[] gpBytes = ReadEntryBytes(gpEntry);

            CheckChunkHash(info.GameplayEntry, gpBytes, info.GameplaySha256,
                validateChecksum && info.GameplaySha256 is not null, contentHash);
            if (gameplayLayout is not null) gpBytes = gameplayLayout.Decode(gpBytes, info);

            var clearance = new ushort[tileCount];
            var area = new int[tileCount];
            var region = new ushort[tileCount];
            var reservations = new GameplayReservation[tileCount];

            int gpOffset = 0;
            for (int i = 0; i < tileCount; i++)
            {
                clearance[i] = BinaryPrimitives.ReadUInt16LittleEndian(gpBytes.AsSpan(gpOffset, 2));
                area[i] = BinaryPrimitives.ReadInt32LittleEndian(gpBytes.AsSpan(gpOffset + 2, 4));
                region[i] = BinaryPrimitives.ReadUInt16LittleEndian(gpBytes.AsSpan(gpOffset + 6, 2));
                int reservationOffset = gpOffset + GameplayChunkData.ReservationOffset;
                reservations[i] = (GameplayReservation)(gameplayTileSize == GameplayChunkData.CompactTileSize
                    ? gpBytes[reservationOffset]
                    : BinaryPrimitives.ReadUInt16LittleEndian(gpBytes.AsSpan(reservationOffset, 2)));
                gpOffset += gameplayTileSize;
            }

            gameplayData = new GameplayChunkData(clearance, area, region, reservations);
        }

        WorldArchiveObject[]? objects = null;
        if (info.Objects is { } descriptor)
        {
            ValidateSafeZipEntryPath(descriptor.Path);
            var entry = zip.GetEntry(descriptor.Path);
            if (entry is null || descriptor.Count < 1 || descriptor.Count > tileCount ||
                entry.Length != descriptor.Count * WorldArchiveObjects.RecordSize || objectDefinitions is null)
                throw new InvalidDataException("Archive object entry is missing or has an invalid length.");
            byte[] bytes = ReadEntryBytes(entry);
            CheckChunkHash(descriptor.Path, bytes, descriptor.Sha256, validateChecksum: true, contentHash: null);
            objects = WorldArchiveObjects.Decode(bytes, info, dims, objectDefinitions);
        }

        return new WorldArchiveChunk(
            info.IndexX,
            info.IndexY,
            info.TileX,
            info.TileY,
            info.Width,
            info.Height,
            tiles,
            gameplayData,
            objects);
    }

    private static void CheckChunkHash(string path, byte[] bytes, string? expected,
        bool validateChecksum, IncrementalHash? contentHash)
    {
        if (!validateChecksum && contentHash is null) return;
        string actual = WorldArchiveHash.Sha256(bytes);
        if (validateChecksum && !string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Checksum mismatch on '{path}': expected {expected}, actual {actual}.");
        contentHash?.AppendData(Encoding.UTF8.GetBytes(actual));
    }

    private static byte[] ReadEntryBytes(ZipArchiveEntry entry)
    {
        byte[] buffer = new byte[checked((int)entry.Length)];
        ReadEntry(entry, buffer);
        return buffer;
    }

    private static void ReadEntry(ZipArchiveEntry entry, Span<byte> buffer)
    {
        using var stream = entry.Open();
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = stream.Read(buffer[totalRead..]);
            if (read == 0)
                throw new InvalidDataException($"Premature end of stream after reading {totalRead} of {buffer.Length} bytes.");
            totalRead += read;
        }
        if (stream.ReadByte() != -1)
            throw new InvalidDataException($"Archive entry '{entry.FullName}' contains trailing bytes.");
    }

    internal static void ValidateSafeZipEntryPath(string entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath))
            throw new InvalidDataException("Archive entry path is empty.");
        if (entryPath.Contains("..") || entryPath.StartsWith('/') || entryPath.Contains('\\') || entryPath.Contains(':'))
            throw new InvalidDataException($"Unsafe entry path in archive: '{entryPath}'.");
    }
}
