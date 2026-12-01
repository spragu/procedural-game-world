using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.Archive;

public static class WorldArchiveReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static WorldArchivePackage ReadFromFile(
        string filePath,
        WorldArchiveReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            throw new FileNotFoundException("World archive file not found.", filePath);

        using var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(fileStream, options, cancellationToken);
    }

    public static WorldArchivePackage Read(
        Stream inputStream,
        WorldArchiveReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputStream);
        options ??= new WorldArchiveReadOptions();
        cancellationToken.ThrowIfCancellationRequested();

        using var zip = new ZipArchive(inputStream, ZipArchiveMode.Read, leaveOpen: true);
        using var contentHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        // 1. Read manifest.json
        var manifestEntry = zip.GetEntry("manifest.json")
            ?? throw new InvalidDataException("World archive does not contain 'manifest.json'.");

        WorldArchiveManifest manifest;
        using (var manifestStream = manifestEntry.Open())
        {
            manifest = JsonSerializer.Deserialize<WorldArchiveManifest>(manifestStream, JsonOptions)
                ?? throw new InvalidDataException("Failed to deserialize 'manifest.json'.");
        }

        if (manifest.SchemaVersion > WorldArchiveManifest.CurrentSchemaVersion)
            throw new NotSupportedException($"Archive schema version {manifest.SchemaVersion} is newer than supported version {WorldArchiveManifest.CurrentSchemaVersion}.");

        var dims = manifest.Dimensions;
        if (dims.Width <= 0 || dims.Height <= 0 || dims.ChunkSize <= 0)
            throw new InvalidDataException($"Invalid world dimensions: {dims.Width}x{dims.Height}, chunk size {dims.ChunkSize}.");

        var scale = new WorldScale(dims.TileSize, dims.Width * dims.TileSize, dims.Height * dims.TileSize);
        if (manifest.FingerprintFormatVersion == WorldFingerprint.PhysicalScaleFormatVersion &&
            (!float.IsFinite(scale.Width) || !float.IsFinite(scale.Height) || dims.TileSize <= 0f ||
             dims.WorldWidth != scale.Width || dims.WorldHeight != scale.Height ||
             dims.WorldExtent != Math.Max(scale.Width, scale.Height)))
        {
            throw new InvalidDataException("Physical world dimensions do not match the raster and tile size.");
        }

        long expectedTileCount = (long)dims.Width * dims.Height;
        long totalEstimatedBytes = expectedTileCount * WorldTile.CanonicalSize +
            (manifest.Layers.HasGameplay ? expectedTileCount * 9 : 0);

        if (totalEstimatedBytes > options.MaxTotalUncompressedBytes)
            throw new InvalidDataException($"Total uncompressed payload size ({totalEstimatedBytes} bytes) exceeds safety cap ({options.MaxTotalUncompressedBytes} bytes).");

        // 2. Prepare full-world arrays if LoadAllChunks is true
        var mapTiles = new WorldTile[expectedTileCount];
        ushort[]? clearanceArray = manifest.Layers.HasGameplay ? new ushort[expectedTileCount] : null;
        int[]? areaArray = manifest.Layers.HasGameplay ? new int[expectedTileCount] : null;
        ushort[]? regionArray = manifest.Layers.HasGameplay ? new ushort[expectedTileCount] : null;
        byte[]? reservationArray = manifest.Layers.HasGameplay ? new byte[expectedTileCount] : null;

        var loadedChunks = new Dictionary<(int X, int Y), WorldArchiveChunk>(manifest.Chunks.Count);

        foreach (var chunkInfo in manifest.Chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateSafeZipEntryPath(chunkInfo.TerrainEntry);
            if (chunkInfo.GameplayEntry is not null)
                ValidateSafeZipEntryPath(chunkInfo.GameplayEntry);

            var chunk = ReadChunkInternal(zip, chunkInfo, options.ValidateChecksums, contentHash);
            loadedChunks[(chunk.IndexX, chunk.IndexY)] = chunk;

            // Copy chunk into global world arrays
            for (int cy = 0; cy < chunk.Height; cy++)
            {
                int worldY = chunk.TileY + cy;
                int worldRowOffset = worldY * dims.Width;
                int chunkRowOffset = cy * chunk.Width;

                for (int cx = 0; cx < chunk.Width; cx++)
                {
                    int worldIndex = worldRowOffset + (chunk.TileX + cx);
                    int chunkIndex = chunkRowOffset + cx;

                    mapTiles[worldIndex] = chunk.Tiles[chunkIndex];

                    if (chunk.Gameplay is { } gp && clearanceArray is not null && areaArray is not null && regionArray is not null && reservationArray is not null)
                    {
                        clearanceArray[worldIndex] = gp.ClearanceSteps[chunkIndex];
                        areaArray[worldIndex] = gp.ConnectedAreas[chunkIndex];
                        regionArray[worldIndex] = gp.Regions[chunkIndex];
                        reservationArray[worldIndex] = (byte)gp.Reservations[chunkIndex];
                    }
                }
            }
        }

        // The content hash covers the chunk digests and the raw metadata bytes
        // in the archive's declared order, including legacy JSON line endings.
        long metadataBudget = options.MaxTotalUncompressedBytes - totalEstimatedBytes;
        var gameplayDto = manifest.Layers.HasGameplay
            ? ReadMetadata<GameplayMetadataDto>(zip, "metadata/gameplay.json", contentHash, ref metadataBudget)
            : null;
        var hydrology = manifest.Layers.HasHydrology
            ? ReadMetadata<WorldHydrology>(zip, "metadata/hydrology.json", contentHash, ref metadataBudget)
            : null;
        string actualContentHash = Convert.ToHexString(contentHash.GetHashAndReset());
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

        // 4. Reconstruct GameplayWorld if present
        GameplayWorld? gameplayWorld = null;
        if (gameplayDto is not null && clearanceArray is not null && areaArray is not null && regionArray is not null && reservationArray is not null)
        {
            var gameplayProfile = manifest.Options.Gameplay
                ?? throw new InvalidDataException("Manifest options missing GameplayProfile despite HasGameplay flag.");

            var worldScale = gameplayProfile.GetScale(map);
            var traversal = new TraversalMap(map, gameplayProfile, worldScale, clearanceArray);
            var connectivity = new ConnectivityMap(traversal, areaArray, gameplayDto.ConnectedAreas);
            var regionMap = new RegionMap(traversal, connectivity, gameplayDto.PlayableAreaId, regionArray, gameplayDto.Regions);

            gameplayWorld = new GameplayWorld(
                regionMap,
                gameplayDto.Entry,
                gameplayDto.Landmark,
                gameplayDto.Routes.ToArray(),
                gameplayDto.Crossings,
                reservationArray,
                gameplayDto.Quality,
                gameplayDto.Landmarks.ToArray(),
                gameplayDto.Sites.ToArray(),
                gameplayDto.Encounters.ToArray(),
                gameplayDto.RoadNetwork);
        }

        return new WorldArchivePackage(manifest, map, gameplayWorld, hydrology, loadedChunks);
    }

    private static T ReadMetadata<T>(ZipArchive zip, string path, IncrementalHash contentHash, ref long budget) where T : class
    {
        var entry = zip.GetEntry(path) ?? throw new InvalidDataException($"Archive metadata missing '{path}'.");
        if (entry.Length < 0 || entry.Length > budget || entry.Length > int.MaxValue)
            throw new InvalidDataException($"Archive metadata '{path}' exceeds the remaining uncompressed size allowance.");

        budget -= entry.Length;
        byte[] bytes = new byte[(int)entry.Length];
        using var stream = entry.Open();
        ReadExact(stream, bytes);
        contentHash.AppendData(bytes);
        return JsonSerializer.Deserialize<T>(bytes, JsonOptions)
            ?? throw new InvalidDataException($"Failed to deserialize '{path}'.");
    }

    public static WorldArchiveChunk ReadChunk(
        ZipArchive archive,
        WorldArchiveManifest manifest,
        int chunkX,
        int chunkY,
        bool validateChecksum = true)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(manifest);

        var chunkInfo = manifest.Chunks.FirstOrDefault(c => c.IndexX == chunkX && c.IndexY == chunkY)
            ?? throw new ArgumentOutOfRangeException(nameof(chunkX), $"Chunk ({chunkX}, {chunkY}) not found in manifest.");

        ValidateSafeZipEntryPath(chunkInfo.TerrainEntry);
        if (chunkInfo.GameplayEntry is not null)
            ValidateSafeZipEntryPath(chunkInfo.GameplayEntry);

        return ReadChunkInternal(archive, chunkInfo, validateChecksum);
    }

    private static WorldArchiveChunk ReadChunkInternal(
        ZipArchive zip,
        WorldArchiveChunkInfo info,
        bool validateChecksum,
        IncrementalHash? contentHash = null)
    {
        var terrainEntry = zip.GetEntry(info.TerrainEntry)
            ?? throw new InvalidDataException($"Missing chunk entry: '{info.TerrainEntry}'.");

        int tileCount = info.Width * info.Height;
        int expectedTerrainBytes = tileCount * WorldTile.CanonicalSize;
        if (terrainEntry.Length != expectedTerrainBytes)
            throw new InvalidDataException($"Chunk '{info.TerrainEntry}' uncompressed length ({terrainEntry.Length}) does not match expected ({expectedTerrainBytes}).");

        byte[] terrainBytes = new byte[expectedTerrainBytes];
        using (var stream = terrainEntry.Open())
        {
            ReadExact(stream, terrainBytes);
        }

        CheckChunkHash(info.TerrainEntry, terrainBytes, info.TerrainSha256, validateChecksum, contentHash);

        var tiles = new WorldTile[tileCount];
        int offset = 0;
        for (int i = 0; i < tileCount; i++)
        {
            tiles[i] = WorldTile.ReadCanonical(terrainBytes.AsSpan(offset, WorldTile.CanonicalSize));
            offset += WorldTile.CanonicalSize;
        }

        GameplayChunkData? gameplayData = null;
        if (info.GameplayEntry is not null)
        {
            var gpEntry = zip.GetEntry(info.GameplayEntry)
                ?? throw new InvalidDataException($"Missing gameplay chunk entry: '{info.GameplayEntry}'.");

            int expectedGpBytes = tileCount * 9;
            if (gpEntry.Length != expectedGpBytes)
                throw new InvalidDataException($"Gameplay chunk '{info.GameplayEntry}' length ({gpEntry.Length}) does not match expected ({expectedGpBytes}).");

            byte[] gpBytes = new byte[expectedGpBytes];
            using (var stream = gpEntry.Open())
            {
                ReadExact(stream, gpBytes);
            }

            CheckChunkHash(info.GameplayEntry, gpBytes, info.GameplaySha256,
                validateChecksum && info.GameplaySha256 is not null, contentHash);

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
                reservations[i] = (GameplayReservation)gpBytes[gpOffset + 8];
                gpOffset += 9;
            }

            gameplayData = new GameplayChunkData(clearance, area, region, reservations);
        }

        return new WorldArchiveChunk(
            info.IndexX,
            info.IndexY,
            info.TileX,
            info.TileY,
            info.Width,
            info.Height,
            tiles,
            gameplayData);
    }

    private static void CheckChunkHash(string path, byte[] bytes, string? expected,
        bool validateChecksum, IncrementalHash? contentHash)
    {
        if (!validateChecksum && contentHash is null) return;
        string actual = ComputeSha256(bytes);
        if (validateChecksum && !string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Checksum mismatch on '{path}': expected {expected}, actual {actual}.");
        contentHash?.AppendData(Encoding.UTF8.GetBytes(actual));
    }

    private static void ReadExact(Stream stream, byte[] buffer)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
            if (read == 0)
                throw new EndOfStreamException($"Premature end of stream after reading {totalRead} of {buffer.Length} bytes.");
            totalRead += read;
        }
    }

    private static void ValidateSafeZipEntryPath(string entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath))
            throw new InvalidDataException("Archive entry path is empty.");
        if (entryPath.Contains("..") || entryPath.StartsWith('/') || entryPath.StartsWith('\\') || entryPath.Contains(':'))
            throw new InvalidDataException($"Unsafe entry path in archive: '{entryPath}'.");
    }

    private static string ComputeSha256(byte[] data)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return Convert.ToHexString(hash);
    }
}
