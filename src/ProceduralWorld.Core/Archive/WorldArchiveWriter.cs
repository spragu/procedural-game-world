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

public static class WorldArchiveWriter
{
    private static readonly DateTimeOffset EntryTimestamp = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void WriteToFile(
        WorldGenerationResult result,
        string filePath,
        WorldArchiveExportOptions? options = null,
        CancellationToken cancellationToken = default) =>
        WriteToFile(result, filePath, options, null, cancellationToken);

    public static void WriteToFile(
        WorldGenerationResult result,
        string filePath,
        WorldArchiveExportOptions? options,
        IProgress<WorldArchiveExportProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            Directory.CreateDirectory(directory);

        using var fileStream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        Write(result, fileStream, options, progress, cancellationToken);
    }

    public static void Write(
        WorldGenerationResult result,
        Stream outputStream,
        WorldArchiveExportOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Write(result, outputStream, options, null, cancellationToken);

    public static void Write(
        WorldGenerationResult result,
        Stream outputStream,
        WorldArchiveExportOptions? options,
        IProgress<WorldArchiveExportProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(outputStream);
        options ??= new WorldArchiveExportOptions();
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        bool schemaTwo = options.SchemaVersion == WorldArchiveManifest.CurrentSchemaVersion;
        if (options.RuntimeOnly && !schemaTwo) throw new NotSupportedException("The runtime archive profile requires schema 2.");
        if (!schemaTwo && result.GenerationPasses?.Any(pass => pass.Name == WorldOverrideLayer.PassName) == true)
            throw new NotSupportedException("Authored overrides require archive schema 2.");
        if (!schemaTwo && result.Map.Options.Gameplay is { } profile &&
            (profile.ExtraObstacles & (WorldObstacleLayers.Hazards | WorldObstacleLayers.SignatureBiomes)) != 0)
            throw new NotSupportedException("Terrain effect footprints require archive schema 2.");

        var map = result.Map;
        var gameplay = options.IncludeGameplay ? result.Gameplay : null;
        var hydrology = options.IncludeHydrology && !options.RuntimeOnly ? result.Hydrology : null;
        WorldParcelPlan? parcelPlan = null;
        if (options.ParcelAreas is { } areas)
        {
            if (!schemaTwo || gameplay is null)
                throw new NotSupportedException("Generated parcels require schema 2 and gameplay metadata.");
            parcelPlan = TerrainParcelPlanner.Build(gameplay, areas.Target, areas.Minimum, cancellationToken);
        }
        bool fullGameplay = gameplay is not null && !options.RuntimeOnly;
        bool wideReservations = fullGameplay && HasWideReservations(gameplay!.Reservations, cancellationToken);

        int width = map.Width;
        int height = map.Height;
        int chunkSize = options.ChunkSize;
        int chunksX = (width + chunkSize - 1) / chunkSize;
        int chunksY = (height + chunkSize - 1) / chunkSize;

        WorldScale scale = map.Scale;
        var catalogues = result.ArchiveCatalogues ?? WorldArchiveCatalogueBuilder.BuildIndices(map.Options.Gameplay,
            map.GameplayLayoutVersion == DungeonGenerator.LayoutVersion);
        var biomeIndices = catalogues.WriteBiomeIndices();
        var snapshot = result.ArchiveCatalogueSnapshot;
        if (snapshot is null && (schemaTwo || result.ArchiveCatalogues is null && !result.TraversalRules.ArchiveJson.IsEmpty))
            snapshot = WorldArchiveCatalogueBuilder.BuildSnapshot(result.TraversalRules, map.Options.Gameplay);
        snapshot?.Validate(catalogues, result.TraversalRules);
        var objectChunks = schemaTwo && gameplay is { Obstacles.Count: > 0 }
            ? WorldArchiveObjectBuilder.GroupByChunk(map, gameplay, snapshot!, catalogues, chunkSize, cancellationToken)
            : null;

        var manifest = new WorldArchiveManifest
        {
            SchemaVersion = options.SchemaVersion,
            ExporterVersion = WorldArchiveManifest.CurrentExporterVersion,
            GeneratorVersion = map.GeneratorVersion,
            GameplayLayoutVersion = map.Options.Gameplay is not null ? map.GameplayLayoutVersion : null,
            GenerationPasses = result.GenerationPasses?.ToList(),
            FingerprintFormatVersion = map.FingerprintFormatVersion,
            Fingerprint = options.RuntimeOnly ? WorldFingerprint.ComputeRuntime(map, cancellationToken)
                : WorldFingerprint.Compute(map, cancellationToken),
            Catalogues = catalogues,
            Dimensions = new WorldArchiveDimensions
            {
                Width = width,
                Height = height,
                WorldExtent = Math.Max(scale.Width, scale.Height),
                WorldWidth = scale.Width,
                WorldHeight = scale.Height,
                TileSize = scale.TileSize,
                HeightScale = map.Options.Terraces?.ElevationScale ?? options.HeightScale,
                SeaLevel = map.Options.SeaLevel,
                ChunkSize = chunkSize,
                ChunksX = chunksX,
                ChunksY = chunksY,
            },
            Layers = new WorldArchiveLayers
            {
                HasTerrain = true,
                HasGameplay = gameplay is not null,
                HasHydrology = hydrology is not null,
                RuntimeOnly = options.RuntimeOnly,
                GameplayReservationBytes = wideReservations ? 2 : null,
            },
            Options = map.Options,
        };
        int gameplayTileSize = GameplayChunkData.CompactTileSize + (wideReservations ? 1 : 0);
        if (schemaTwo || options.UsePlanarLayers)
        {
            manifest.Layers.TerrainPlanes = WorldArchivePlaneLayout.DescribeTerrain(manifest.Dimensions, options.RuntimeOnly);
            if (fullGameplay)
                manifest.Layers.GameplayPlanes = WorldArchivePlaneLayout.DescribeGameplay(manifest.Dimensions, gameplayTileSize);
        }
        var terrainLayout = WorldArchivePlaneLayout.Terrain(manifest.Dimensions, manifest.Layers.TerrainPlanes, options.RuntimeOnly);
        var gameplayLayout = WorldArchivePlaneLayout.Gameplay(manifest.Dimensions, manifest.Layers.GameplayPlanes, gameplayTileSize);

        using var portableOutput = schemaTwo ? new WorldArchiveZipOutput(outputStream) : null;
        using var zip = new ZipArchive(portableOutput ?? outputStream, ZipArchiveMode.Create, leaveOpen: true);
        using var hashAggregator = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        int totalChunks = chunksX * chunksY;
        int completedChunks = 0;
        progress?.Report(new WorldArchiveExportProgress("chunks", 0, totalChunks));

        // Chunks
        for (int cy = 0; cy < chunksY; cy++)
        {
            for (int cx = 0; cx < chunksX; cx++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int tileX = cx * chunkSize;
                int tileY = cy * chunkSize;
                int chunkW = Math.Min(chunkSize, width - tileX);
                int chunkH = Math.Min(chunkSize, height - tileY);
                var chunk = new WorldArchiveChunkInfo
                {
                    IndexX = cx,
                    IndexY = cy,
                    TileX = tileX,
                    TileY = tileY,
                    Width = chunkW,
                    Height = chunkH,
                };

                // 1. Terrain chunk
                string terrainEntryPath = $"chunks/{cx:D4}_{cy:D4}/terrain.bin";
                byte[] terrainBytes = EncodeTerrainChunk(map, tileX, tileY, chunkW, chunkH, biomeIndices);
                if (terrainLayout is not null) terrainBytes = terrainLayout.Encode(terrainBytes, chunk);
                string terrainSha = ComputeSha256(terrainBytes);
                hashAggregator.AppendData(Encoding.UTF8.GetBytes(terrainSha));

                var terrainEntry = CreateEntry(terrainEntryPath);
                using (var entryStream = terrainEntry.Open())
                {
                    entryStream.Write(terrainBytes);
                }

                // 2. Gameplay chunk (if present)
                string? gameplayEntryPath = null;
                long? gameplayBytesLength = null;
                string? gameplaySha = null;

                if (fullGameplay)
                {
                    gameplayEntryPath = $"chunks/{cx:D4}_{cy:D4}/gameplay.bin";
                    byte[] gameplayBytes = EncodeGameplayChunk(gameplay!, tileX, tileY, chunkW, chunkH, width, wideReservations);
                    if (gameplayLayout is not null) gameplayBytes = gameplayLayout.Encode(gameplayBytes, chunk);
                    gameplayBytesLength = gameplayBytes.Length;
                    gameplaySha = ComputeSha256(gameplayBytes);
                    hashAggregator.AppendData(Encoding.UTF8.GetBytes(gameplaySha));

                    var gameplayEntry = CreateEntry(gameplayEntryPath);
                    using (var entryStream = gameplayEntry.Open())
                    {
                        entryStream.Write(gameplayBytes);
                    }
                }

                chunk.TerrainEntry = terrainEntryPath;
                chunk.TerrainBytes = terrainBytes.Length;
                chunk.TerrainSha256 = terrainSha;
                chunk.GameplayEntry = gameplayEntryPath;
                chunk.GameplayBytes = gameplayBytesLength;
                chunk.GameplaySha256 = gameplaySha;
                if (objectChunks is not null && objectChunks.TryGetValue((cx, cy), out var objects))
                {
                    byte[] bytes = WorldArchiveObjects.Encode(objects);
                    string path = $"chunks/{cx:D4}_{cy:D4}/objects.bin";
                    chunk.Objects = new WorldArchiveObjectEntry(path, objects.Count, ComputeSha256(bytes));
                    using var objectStream = CreateEntry(path).Open();
                    objectStream.Write(bytes);
                }
                manifest.Chunks.Add(chunk);

                completedChunks++;
                progress?.Report(new WorldArchiveExportProgress("chunks", completedChunks, totalChunks));
            }
        }

        // Gameplay metadata
        progress?.Report(new WorldArchiveExportProgress("metadata", completedChunks, totalChunks));
        if (gameplay is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var gameplayDto = new GameplayMetadataDto
            {
                PlayableAreaId = gameplay.Regions.PlayableAreaId,
                Entry = gameplay.Entry,
                Landmark = gameplay.Landmark,
                Landmarks = gameplay.Landmarks.ToList(),
                Routes = options.RuntimeOnly ? [] : gameplay.Routes.ToList(),
                Crossings = options.RuntimeOnly ? [] : gameplay.Crossings.ToList(),
                Landings = gameplay.Landings.ToList(),
                RoadNetwork = options.RuntimeOnly ? null : gameplay.RoadNetwork,
                Regions = gameplay.Regions.Regions.ToList(),
                ConnectedAreas = options.RuntimeOnly ? [] : gameplay.Regions.Connectivity.Areas.ToList(),
                Sites = gameplay.Sites.ToList(),
                Encounters = gameplay.Encounters.ToList(),
                Quality = gameplay.Quality,
                ParcelPlan = parcelPlan,
            };

            byte[] gameplayMetaBytes = JsonSerializer.SerializeToUtf8Bytes(gameplayDto, JsonOptions);
            hashAggregator.AppendData(gameplayMetaBytes);

            var metaEntry = CreateEntry("metadata/gameplay.json");
            using var metaStream = metaEntry.Open();
            metaStream.Write(gameplayMetaBytes);
        }

        // Hydrology metadata
        if (hydrology is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] hydroBytes = JsonSerializer.SerializeToUtf8Bytes(hydrology, JsonOptions);
            hashAggregator.AppendData(hydroBytes);

            var hydroEntry = CreateEntry("metadata/hydrology.json");
            using var hydroStream = hydroEntry.Open();
            hydroStream.Write(hydroBytes);
        }

        if (gameplay is not null && !gameplay.Collision.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var collision = MemoryMarshal.AsBytes(gameplay.Collision);
            manifest.CollisionSha256 = ComputeSha256(collision);
            using var collisionStream = CreateEntry(WorldArchiveManifest.CollisionEntryName).Open();
            collisionStream.Write(collision);
        }

        if (!result.TraversalRules.ArchiveJson.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var traversalStream = CreateEntry(TerrainTraversalRules.ArchiveEntryName).Open();
            traversalStream.Write(result.TraversalRules.ArchiveJson);
        }

        if (snapshot is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions);
            if (bytes.Length > WorldArchiveCatalogueSnapshot.MaximumArchiveBytes)
                throw new InvalidDataException("Archive catalogue snapshot is too large.");
            manifest.CatalogueSha256 = ComputeSha256(bytes);
            using var snapshotStream = CreateEntry(WorldArchiveCatalogueSnapshot.EntryName).Open();
            snapshotStream.Write(bytes);
        }

        byte[] payloadDigest = hashAggregator.GetHashAndReset();
        manifest.ContentHash = schemaTwo
            ? WorldArchiveManifestContract.ComputeSchemaTwoHash(manifest, payloadDigest)
            : Convert.ToHexString(payloadDigest);

        var manifestEntry = CreateEntry("manifest.json");
        using (var manifestStream = manifestEntry.Open())
        {
            JsonSerializer.Serialize(manifestStream, manifest, schemaTwo ? WorldArchiveManifestContract.SchemaTwoJson : JsonOptions);
        }
        if (portableOutput is not null)
        {
            portableOutput.BeginDirectory();
            zip.Dispose();
            portableOutput.CompleteDirectory();
        }

        ZipArchiveEntry CreateEntry(string path)
        {
            var entry = zip.CreateEntry(path, options.CompressionLevel);
            entry.LastWriteTime = EntryTimestamp;
            return entry;
        }
    }

    private static byte[] EncodeTerrainChunk(WorldMap map, int tileX, int tileY, int width, int height, ushort[] biomeIndices)
    {
        byte[] buffer = new byte[width * height * WorldTile.CanonicalSize];
        int offset = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var tile = map[tileX + x, tileY + y];
                tile.WriteCanonical(buffer.AsSpan(offset, WorldTile.CanonicalSize), checked((byte)biomeIndices[(byte)tile.Biome]));
                offset += WorldTile.CanonicalSize;
            }
        }
        return buffer;
    }

    private static bool HasWideReservations(ReadOnlySpan<GameplayReservation> reservations, CancellationToken cancellationToken)
    {
        for (int index = 0; index < reservations.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if ((ushort)reservations[index] > byte.MaxValue) return true;
        }
        return false;
    }

    private static byte[] EncodeGameplayChunk(GameplayWorld gameplay, int tileX, int tileY, int width, int height,
        int mapWidth, bool wideReservations)
    {
        int gameplayTileSize = GameplayChunkData.CompactTileSize + (wideReservations ? 1 : 0);
        byte[] buffer = new byte[width * height * gameplayTileSize];
        int offset = 0;
        var clearance = gameplay.Traversal.ClearanceSteps;
        var regions = gameplay.Regions.Labels;
        var reservations = gameplay.Reservations;
        var connectivity = gameplay.Regions.Connectivity;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int mapIndex = (tileY + y) * mapWidth + (tileX + x);
                ushort clear = clearance[mapIndex];
                int area = connectivity.AreaAt(tileX + x, tileY + y);
                ushort reg = regions[mapIndex];
                ushort res = (ushort)reservations[mapIndex];

                BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset, 2), clear);
                BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset + 2, 4), area);
                BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset + 6, 2), reg);
                int reservationOffset = offset + GameplayChunkData.ReservationOffset;
                if (wideReservations)
                    BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(reservationOffset, 2), res);
                else
                    buffer[reservationOffset] = (byte)res;
                offset += gameplayTileSize;
            }
        }
        return buffer;
    }

    private static string ComputeSha256(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return Convert.ToHexString(hash);
    }
}
