using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using Xunit;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldArchiveTests
{
    private static readonly JsonSerializerOptions TestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public void SchemaTwoManifestCanonicalInputRetainsDecimalTokens()
    {
        var source = """
            {
              "dimensions": { "seaLevel": 0.419999987, "worldWidth": 4.096e3 },
              "contentHash": "original",
              "options": { "seaLevel": 0.42 }
            }
            """u8.ToArray();

        byte[] canonical = WorldArchiveManifestContract.CanonicalManifest(source);
        Assert.Equal("""{"dimensions":{"seaLevel":0.419999987,"worldWidth":4.096e3},"contentHash":"","options":{"seaLevel":0.42}}""",
            Encoding.UTF8.GetString(canonical));
        Assert.Throws<InvalidDataException>(() => WorldArchiveManifestContract.CanonicalManifest(
            """{"contentHash":"first","contentHash":"second"}"""u8.ToArray()));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public void FullWorldRoundTripPreservesAllFieldsAndMetadataAndMatchesFingerprint(bool planar, int schema)
    {
        var options = new WorldGenerationOptions
        {
            Seed = 1337,
            Width = 512,
            Height = 320,
            Gameplay = new GameplayProfile
            {
                WorldExtent = 1024f,
                CoastalLandingCount = 4,
            },
        };

        var original = WorldGenerator.GenerateDetailed(options);
        string originalFingerprint = WorldFingerprint.Compute(original.Map);

        using var memoryStream = new MemoryStream();
        WorldArchiveWriter.Write(original, memoryStream, new WorldArchiveExportOptions
        {
            ChunkSize = 128,
            HeightScale = 40f,
            UsePlanarLayers = planar,
            SchemaVersion = schema,
        });

        memoryStream.Position = 0;
        var package = WorldArchiveReader.Read(memoryStream);

        Assert.True(package.VerifyIntegrity(out string? error), error);

        // 1. Manifest checks
        Assert.Equal(schema, package.Manifest.SchemaVersion);
        Assert.Equal(options.Width, package.Manifest.Dimensions.Width);
        Assert.Equal(options.Height, package.Manifest.Dimensions.Height);
        Assert.Equal(4, package.Manifest.Dimensions.ChunksX);
        Assert.Equal(3, package.Manifest.Dimensions.ChunksY);
        Assert.Equal(12, package.Manifest.Chunks.Count);
        Assert.True(package.Manifest.Layers.HasTerrain);
        Assert.True(package.Manifest.Layers.HasGameplay);
        Assert.True(package.Manifest.Layers.HasHydrology);
        Assert.Equal(planar, package.Manifest.Layers.TerrainPlanes is { Count: 8 });
        Assert.Equal(planar, package.Manifest.Layers.GameplayPlanes is { Count: 4 });
        Assert.Null(package.Manifest.Layers.GameplayReservationBytes);
        Assert.All(package.Manifest.Chunks, chunk => Assert.Equal(9L * chunk.Width * chunk.Height, chunk.GameplayBytes));
        string[] passNames = ["mask", "elevation", "sea level", "slope+shore", "temperature",
            "moisture", "hydrology", "danger", "classify", "gameplay crossings", "gameplay progression",
            "gameplay construction", "gameplay regions", "gameplay sites and encounters", "gameplay obstacles",
            "gameplay final traversal", "gameplay obstacle validation"];
        Assert.NotNull(package.Manifest.GenerationPasses);
        Assert.Equal(passNames.Select(name => new GenerationPassVersion(name,
                name switch { "gameplay obstacles" => 5, "classify" => 4, "moisture" or "hydrology" or "gameplay progression" => 2, _ => 1 })),
            package.Manifest.GenerationPasses);
        Assert.Equal(package.Manifest.GenerationPasses, package.ToGenerationResult().GenerationPasses);

        // 2. Fingerprint check
        string restoredFingerprint = WorldFingerprint.Compute(package.Map);
        Assert.Equal(originalFingerprint, restoredFingerprint);
        Assert.Equal(originalFingerprint, package.Manifest.Fingerprint);

        // 3. Tile-by-tile equality
        var origTiles = original.Map.Tiles;
        var restTiles = package.Map.Tiles;
        Assert.Equal(origTiles.Length, restTiles.Length);

        Span<byte> origBuf = stackalloc byte[WorldTile.CanonicalSize];
        Span<byte> restBuf = stackalloc byte[WorldTile.CanonicalSize];
        for (int i = 0; i < origTiles.Length; i++)
        {
            origTiles[i].WriteCanonical(origBuf);
            restTiles[i].WriteCanonical(restBuf);
            Assert.True(origBuf.SequenceEqual(restBuf), $"Tile mismatch at index {i}");
        }

        // 4. Gameplay equality
        Assert.NotNull(package.Gameplay);
        var origGp = original.Gameplay!;
        var restGp = package.Gameplay!;
        Assert.Equal(original.TraversalRules.ArchiveJson.ToArray(), package.TraversalRules.ArchiveJson.ToArray());
        Assert.Equal(0.8f, restGp.Traversal.Rules.Multiplier(BiomeId.Glacier));
        Assert.NotNull(package.Manifest.CollisionSha256);
        Assert.Contains(origGp.Collision.ToArray(), value => value != WorldTileCollision.None);
        Assert.Equal(origGp.Collision.ToArray(), restGp.Collision.ToArray());
        if (schema == 2)
        {
            ulong StableId(WorldObstacle item) => WorldArchiveObjects.ComputeId(item.ArchetypeId, item.WorldX, item.WorldY);
            Assert.NotEmpty(origGp.Obstacles);
            Assert.Equal(origGp.Obstacles.OrderBy(StableId), restGp.Obstacles.OrderBy(StableId));
            var occupied = package.Manifest.Chunks.First(chunk => chunk.Objects is not null);
            var stored = package.GetChunk(occupied.IndexX, occupied.IndexY)!;
            Assert.Equal(occupied.Objects!.Count, stored.Objects.Count);
            memoryStream.Position = 0;
            using var zip = new ZipArchive(memoryStream, ZipArchiveMode.Read, leaveOpen: true);
            var streamed = WorldArchiveReader.ReadChunk(zip, package.Manifest, occupied.IndexX, occupied.IndexY);
            Assert.Equal(stored.Objects, streamed.Objects);
        }
        else
        {
            Assert.All(package.Chunks.Values, chunk => Assert.Empty(chunk.Objects));
        }

        Assert.Equal(origGp.Entry, restGp.Entry);
        Assert.Equal(origGp.Landmarks.Count, restGp.Landmarks.Count);
        Assert.Equal(origGp.Routes.Count, restGp.Routes.Count);
        Assert.Equal(origGp.Crossings.Count, restGp.Crossings.Count);
        Assert.Equal(origGp.Landings.Count, restGp.Landings.Count);
        Assert.Equal(origGp.Sites.Count, restGp.Sites.Count);
        Assert.Equal(origGp.Encounters.Count, restGp.Encounters.Count);
        Assert.Equal(origGp.Regions.Regions.Count, restGp.Regions.Regions.Count);

        // Test reservations & traversal at strategic points
        Assert.Equal(origGp.CanPlayerSpawnAt(origGp.Entry.X, origGp.Entry.Y), restGp.CanPlayerSpawnAt(restGp.Entry.X, restGp.Entry.Y));
        for (int y = 0; y < options.Height; y += 32)
        {
            for (int x = 0; x < options.Width; x += 32)
            {
                Assert.Equal(origGp.ReservationAt(x, y), restGp.ReservationAt(x, y));
                Assert.Equal(origGp.CanSpawnAt(x, y), restGp.CanSpawnAt(x, y));
                Assert.Equal(origGp.Traversal.ClearanceAt(x, y), restGp.Traversal.ClearanceAt(x, y));
                Assert.Equal(origGp.Regions.RegionAt(x, y), restGp.Regions.RegionAt(x, y));
            }
        }

        // 5. Hydrology equality
        Assert.NotNull(package.Hydrology);
        var origHydro = original.Hydrology!;
        var restHydro = package.Hydrology!;

        Assert.Equal(origHydro.OceanTiles, restHydro.OceanTiles);
        Assert.Equal(origHydro.RiverTiles, restHydro.RiverTiles);
        Assert.Equal(origHydro.LakeTiles, restHydro.LakeTiles);
        Assert.Equal(origHydro.Lakes.Count, restHydro.Lakes.Count);
        Assert.Equal(origHydro.Headwaters.Count, restHydro.Headwaters.Count);
        Assert.Equal(origHydro.Confluences.Count, restHydro.Confluences.Count);
    }

    [Theory]
    [InlineData(false, "checksum mismatch")]
    [InlineData(true, "one byte per tile")]
    public void RejectsCollisionPlaneCorruption(bool truncate, string message)
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive);
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Update, leaveOpen: true))
        {
            using var plane = zip.GetEntry(WorldArchiveManifest.CollisionEntryName)!.Open();
            if (truncate) plane.SetLength(plane.Length - 1);
            else
            {
                int first = plane.ReadByte();
                plane.Position = 0;
                plane.WriteByte((byte)(first ^ (byte)WorldTileCollision.BlocksSight));
            }
        }
        archive.Position = 0;

        var failure = Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(archive,
            new WorldArchiveReadOptions { ValidateChecksums = false }));
        Assert.Contains(message, failure.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WideReservationFlagsRoundTripInBothArchiveReaders(bool planar)
    {
        var original = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        var gameplay = original.Gameplay!;
        var reservations = gameplay.Reservations.ToArray();
        var entry = gameplay.Entry;
        int index = original.Map.Index(entry.X, entry.Y);
        reservations[index] |= GameplayReservation.ObstacleKeepOut;
        var withKeepOut = new GameplayWorld(gameplay.Regions, entry, gameplay.Landmark, gameplay.Routes.ToArray(),
            gameplay.Crossings.ToList(), reservations, gameplay.Quality, gameplay.Landmarks.ToArray(),
            gameplay.Sites.ToArray(), gameplay.Encounters.ToArray(), gameplay.RoadNetwork);
        var world = new WorldGenerationResult(original.Map, original.Timings.ToList(), original.Elapsed,
            original.MaxDegreeOfParallelism, withKeepOut, original.Hydrology, original.GenerationPasses?.ToList());

        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive, new WorldArchiveExportOptions { ChunkSize = 128, UsePlanarLayers = planar });
        archive.Position = 0;
        var package = WorldArchiveReader.Read(archive);

        Assert.True(package.VerifyIntegrity(out string? error), error);
        Assert.Equal(2, package.Manifest.Layers.GameplayReservationBytes);
        Assert.Equal(reservations, package.Gameplay!.Reservations.ToArray());
        Assert.All(package.Manifest.Chunks, chunk => Assert.Equal(10L * chunk.Width * chunk.Height, chunk.GameplayBytes));
        archive.Position = 0;
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read);
        int chunkX = entry.X / 128;
        int chunkY = entry.Y / 128;
        var chunk = WorldArchiveReader.ReadChunk(zip, package.Manifest, chunkX, chunkY);
        int localIndex = (entry.Y - chunk.TileY) * chunk.Width + entry.X - chunk.TileX;
        Assert.Equal(reservations[index], chunk.Gameplay!.Reservations[localIndex]);

        package.Manifest.Layers.GameplayReservationBytes = 3;
        Assert.Throws<InvalidDataException>(() => WorldArchiveReader.ReadChunk(zip, package.Manifest, chunkX, chunkY));
    }

    [Fact]
    public void TerrainOnlyWorldRoundTripPreservesMapAndOmitsGameplay()
    {
        var options = new WorldGenerationOptions
        {
            Seed = 42,
            Width = 128,
            Height = 128,
            Gameplay = null,
        };

        var original = WorldGenerator.GenerateDetailed(options);
        string originalFingerprint = WorldFingerprint.Compute(original.Map);

        using var memoryStream = new MemoryStream();
        WorldArchiveWriter.Write(original, memoryStream, new WorldArchiveExportOptions
        {
            ChunkSize = 64,
        });

        memoryStream.Position = 0;
        var package = WorldArchiveReader.Read(memoryStream);

        Assert.True(package.VerifyIntegrity(out _));
        Assert.False(package.Manifest.Layers.HasGameplay);
        Assert.Null(package.Gameplay);
        Assert.NotNull(package.Manifest.GenerationPasses);
        Assert.DoesNotContain(package.Manifest.GenerationPasses, pass => pass.Name.StartsWith("gameplay", StringComparison.Ordinal));
        Assert.Equal(originalFingerprint, WorldFingerprint.Compute(package.Map));
    }

    [Fact]
    public void PhysicalWorldSizeDeterminesTerrainOnlyArchiveScale()
    {
        var size = new WorldSize(320f, 190f, 5f);
        var options = new WorldGenerationOptions { Size = size };
        var world = WorldGenerator.GenerateDetailed(options);
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive);

        archive.Position = 0;
        var package = WorldArchiveReader.Read(archive);
        Assert.True(package.VerifyIntegrity(out var error), error);
        Assert.Equal(size, package.Manifest.Options.Size);
        Assert.Equal(64, package.Map.Width);
        Assert.Equal(38, package.Map.Height);
        Assert.Equal(320f, package.Manifest.Dimensions.WorldWidth);
        Assert.Equal(190f, package.Manifest.Dimensions.WorldHeight);
        Assert.Equal(5f, package.Manifest.Dimensions.TileSize);
    }

    [Fact]
    public void ReadAcceptsArchiveWithoutGenerationPassVersions()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Width = 64, Height = 64 });
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive);

        archive.Position = 0;
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Update, leaveOpen: true))
            zip.GetEntry(WorldArchiveCatalogueSnapshot.EntryName)!.Delete();
        EditJsonEntry(archive, "manifest.json", manifest =>
        {
            Assert.True(manifest.Remove("generationPasses"));
            Assert.True(manifest.Remove("catalogues"));
            Assert.True(manifest.Remove("catalogueSha256"));
        });

        archive.Position = 0;
        var package = WorldArchiveReader.Read(archive);
        Assert.Null(package.Manifest.GenerationPasses);
        Assert.Null(package.Manifest.Catalogues);
        Assert.Null(package.ToGenerationResult().GenerationPasses);
        Assert.True(package.VerifyIntegrity(out var error), error);
    }

    [Fact]
    public void ArchiveBiomeIndicesCanBeReorderedWithoutChangingAnyTile()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Width = 16, Height = 16 });
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive, new WorldArchiveExportOptions { ChunkSize = 16, IncludeHydrology = false });
        string digest;
        const string terrainPath = "chunks/0000_0000/terrain.bin";
        archive.Position = 0;
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Update, leaveOpen: true))
        {
            var original = zip.GetEntry(terrainPath)!;
            var data = new byte[original.Length];
            using (var stream = original.Open()) stream.ReadExactly(data);
            for (int offset = 0; offset < data.Length; offset += WorldTile.CanonicalSize)
                data[offset] = AlternateIndex(data[offset]);
            original.Delete();
            using (var stream = zip.CreateEntry(terrainPath).Open()) stream.Write(data);
            digest = Convert.ToHexString(SHA256.HashData(data));
        }
        EditJsonEntry(archive, "manifest.json", manifest =>
        {
            var catalogues = manifest["catalogues"]!;
            Assert.NotEmpty(catalogues["obstacleArchetypes"]!.AsArray());
            Assert.NotEmpty(catalogues["regionThemes"]!.AsArray());
            foreach (var entry in catalogues["biomes"]!.AsArray())
                entry!["index"] = AlternateIndex(entry["index"]!.GetValue<byte>());
            manifest["chunks"]![0]!["terrainSha256"] = digest;
            manifest["contentHash"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(digest)));
        });
        archive.Position = 0;
        var package = WorldArchiveReader.Read(archive);
        Assert.True(package.VerifyIntegrity(out var error), error);
        Assert.Equal(world.Map.Tiles.ToArray(), package.Map.Tiles.ToArray());

        archive.Position = 0;
        using var streaming = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
        Assert.Equal(world.Map.Tiles.ToArray(), WorldArchiveReader.ReadChunk(streaming, package.Manifest, 0, 0).Tiles);

        static byte AlternateIndex(byte original) => (byte)(byte.MaxValue - original);
    }

    [Fact]
    public void DuplicateBiomeCatalogueIndicesAreRejected()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Width = 16, Height = 16 });
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive);
        EditJsonEntry(archive, "manifest.json", manifest =>
        {
            var entries = manifest["catalogues"]!["biomes"]!.AsArray();
            entries[1]!["index"] = entries[0]!["index"]!.GetValue<int>();
        });
        archive.Position = 0;
        Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(archive));
    }

    [Fact]
    public void ReaderSkipsAnOptionalPlaneWithADifferentResolution()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Width = 16, Height = 16 });
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive, new WorldArchiveExportOptions { ChunkSize = 16, IncludeHydrology = false, UsePlanarLayers = true });
        string digest;
        int length;
        const string terrainPath = "chunks/0000_0000/terrain.bin";
        archive.Position = 0;
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry(terrainPath)!;
            const int extraBytes = 8 * 4;
            var data = new byte[entry.Length + extraBytes];
            data.AsSpan(0, extraBytes).Fill(0x6A);
            using (var stream = entry.Open()) stream.ReadExactly(data.AsSpan(extraBytes));
            entry.Delete();
            using (var stream = zip.CreateEntry(terrainPath).Open()) stream.Write(data);
            digest = Convert.ToHexString(SHA256.HashData(data));
            length = data.Length;
        }
        EditJsonEntry(archive, "manifest.json", manifest =>
        {
            manifest["layers"]!["terrainPlanes"]!.AsArray().Insert(0, new JsonObject
            {
                ["name"] = "weather",
                ["type"] = "uint8",
                ["width"] = 8,
                ["height"] = 4,
                ["encoding"] = "raw",
                ["required"] = false,
            });
            manifest["chunks"]![0]!["terrainBytes"] = length;
            manifest["chunks"]![0]!["terrainSha256"] = digest;
            manifest["contentHash"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(digest)));
        });
        var decoded = WorldArchiveReader.Read(archive);
        Assert.True(decoded.VerifyIntegrity(out var error), error);
        Assert.Equal(world.Map.Tiles.ToArray(), decoded.Map.Tiles.ToArray());

        EditJsonEntry(archive, "manifest.json", manifest => manifest["layers"]!["terrainPlanes"]![0]!["required"] = true);
        Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(archive));
    }

    [Fact]
    public void ArchiveWithoutTraversalTableRetainsLegacyRulesOnReexport()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Width = 64, Height = 64 });
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive);
        archive.Position = 0;
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry(TerrainTraversalRules.ArchiveEntryName)!.Delete();
            zip.GetEntry(WorldArchiveCatalogueSnapshot.EntryName)!.Delete();
        }
        EditJsonEntry(archive, "manifest.json", manifest => Assert.True(manifest.Remove("catalogueSha256")));

        archive.Position = 0;
        var package = WorldArchiveReader.Read(archive);
        Assert.True(package.VerifyIntegrity(out var error), error);
        Assert.False(package.TraversalRules.CanWalk(BiomeId.Glacier));
        Assert.False(package.TraversalRules.CanWalk(BiomeId.ShallowWater));
        Assert.True(package.TraversalRules.CanWalk(BiomeId.Stream));

        using var copy = new MemoryStream();
        WorldArchiveWriter.Write(package.ToGenerationResult(), copy);
        copy.Position = 0;
        using var rewritten = new ZipArchive(copy, ZipArchiveMode.Read);
        Assert.Null(rewritten.GetEntry(TerrainTraversalRules.ArchiveEntryName));
    }

    [Fact]
    public void ArchiveCatalogueUsesAndPreservesItsOwnObstacleDefinitions()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Width = 16, Height = 16 });
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive);
        const string archiveId = "archived-oak";
        EditJsonEntry(archive, WorldArchiveCatalogueSnapshot.EntryName, snapshot =>
        {
            var oak = snapshot["obstacles"]!.AsArray().Single(entry => (string?)entry!["id"] == "oak")!;
            oak["id"] = archiveId;
            oak["width"] = 7.5f;
            oak["depth"] = 7.5f;
            oak["tags"] = new JsonArray(JsonValue.Create("archived-wood"));
        });
        string digest;
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true))
        using (var stream = zip.GetEntry(WorldArchiveCatalogueSnapshot.EntryName)!.Open())
            digest = Convert.ToHexString(SHA256.HashData(stream));
        EditJsonEntry(archive, "manifest.json", manifest =>
        {
            manifest["catalogueSha256"] = digest;
            var oak = manifest["catalogues"]!["obstacleArchetypes"]!.AsArray().Single(entry => (string?)entry!["id"] == "oak")!;
            oak["id"] = archiveId;
        });

        var package = WorldArchiveReader.Read(archive);
        var snapshot = Assert.IsType<WorldArchiveCatalogueSnapshot>(package.CatalogueSnapshot);
        var definition = Assert.Single(snapshot.Obstacles, item => item.Id == archiveId);
        Assert.Equal(7.5f, definition.Width);
        Assert.Equal("archived-wood", Assert.Single(definition.Tags));
        Assert.Contains(snapshot.Obstacles, item => item.Structure is { OccupiedCells.Count: > 1 });
        Assert.DoesNotContain(snapshot.Obstacles, item => item.Id == "oak");

        using var copy = new MemoryStream();
        WorldArchiveWriter.Write(package.ToGenerationResult(), copy);
        copy.Position = 0;
        var rewritten = WorldArchiveReader.Read(copy);
        Assert.Equal(7.5f, Assert.Single(rewritten.CatalogueSnapshot!.Obstacles, item => item.Id == archiveId).Width);
        Assert.Equal(package.Manifest.ContentHash, rewritten.Manifest.ContentHash);
        Assert.True(rewritten.VerifyIntegrity(out var error), error);
    }

    [Fact]
    public void ArchiveCatalogueRejectsAReplacedTraversalTable()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Width = 16, Height = 16 });
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive);
        EditJsonEntry(archive, TerrainTraversalRules.ArchiveEntryName, table => table["movementMultipliers"]!["Stream"] = 0.5f);
        Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(archive));
    }

    [Fact]
    public void VerifyIntegrityHonorsArchiveFingerprintFormat()
    {
        var options = new WorldGenerationOptions
        {
            Seed = 1337, Width = 16, Height = 16, Shape = ContinentShape.Continent,
            OceanRim = 0.18f, SeaLevel = 0.42f, TerrainScale = 2.6f, CoastWarp = 0.34f,
            MountainStrength = 0.42f, LatitudeStrength = 0.85f, TemperatureBias = 0f, MoistureBias = 0f,
            RiverCount = 42, TransitionSoftness = 0.055f, DifficultyStrength = 0.85f,
            DifficultyCurve = 1.6f, DifficultyWarp = 0.28f,
        };
        var map = new WorldMap(options, new WorldTile[256], generatorVersion: 7, fingerprintFormatVersion: 4);
        var world = new WorldGenerationResult(map, [], TimeSpan.Zero, 1);
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive);

        EditJsonEntry(archive, "manifest.json", manifest =>
        {
            manifest.Remove("fingerprintFormatVersion");
            manifest["fingerprint"] = "2B02C24A9357E22556CDB98EC95EAEDE9985CE48D5D3A1DF351616AEF9D6E8B3";
        });
        var legacy = WorldArchiveReader.Read(archive);
        Assert.Equal(4, legacy.Manifest.FingerprintFormatVersion);
        Assert.True(legacy.VerifyIntegrity(out var legacyError), legacyError);

        EditJsonEntry(archive, "manifest.json", manifest => manifest["fingerprintFormatVersion"] = int.MaxValue);
        var newer = WorldArchiveReader.Read(archive);
        Assert.False(newer.VerifyIntegrity(out var error));
        Assert.Contains("Unsupported world fingerprint format", error);
    }

    private static void EditJsonEntry(MemoryStream archive, string path, Action<JsonObject> edit)
    {
        archive.Position = 0;
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry(path)!;
            JsonObject manifest;
            using (var stream = entry.Open())
                manifest = JsonNode.Parse(stream)!.AsObject();
            edit(manifest);
            entry.Delete();
            using var replacement = zip.CreateEntry(path).Open();
            JsonSerializer.Serialize(replacement, manifest);
        }
        archive.Position = 0;
    }

    [Fact]
    public void DisabledHydrologyWorldRoundTripOmitsHydrology()
    {
        var options = new WorldGenerationOptions
        {
            Seed = 99,
            Width = 128,
            Height = 128,
            RiverCount = 0,
            Gameplay = null,
        };

        var original = WorldGenerator.GenerateDetailed(options);
        using var memoryStream = new MemoryStream();
        WorldArchiveWriter.Write(original, memoryStream, new WorldArchiveExportOptions
        {
            ChunkSize = 64,
        });

        memoryStream.Position = 0;
        var package = WorldArchiveReader.Read(memoryStream);

        Assert.False(package.Manifest.Layers.HasHydrology);
        Assert.Null(package.Hydrology);
    }

    [Fact]
    public void ReadChunkIndependentlyStreamsSingleChunkWithoutFullDecode()
    {
        var options = new WorldGenerationOptions
        {
            Seed = 1337,
            Width = 256,
            Height = 256,
            Gameplay = null,
        };

        var original = WorldGenerator.GenerateDetailed(options);

        using var memoryStream = new MemoryStream();
        WorldArchiveWriter.Write(original, memoryStream, new WorldArchiveExportOptions
        {
            ChunkSize = 64,
        });

        memoryStream.Position = 0;
        using var zip = new ZipArchive(memoryStream, ZipArchiveMode.Read);

        var manifestEntry = zip.GetEntry("manifest.json")!;
        WorldArchiveManifest manifest;
        using (var stream = manifestEntry.Open())
        {
            manifest = JsonSerializer.Deserialize<WorldArchiveManifest>(stream, TestJsonOptions)!;
        }

        // Read single chunk (1, 2)
        var chunk = WorldArchiveReader.ReadChunk(zip, manifest, 1, 2, validateChecksum: true);

        Assert.Equal(1, chunk.IndexX);
        Assert.Equal(2, chunk.IndexY);
        Assert.Equal(64, chunk.TileX);
        Assert.Equal(128, chunk.TileY);
        Assert.Equal(64, chunk.Width);
        Assert.Equal(64, chunk.Height);

        // Verify tile sample in this chunk matches world map
        var chunkTile = chunk.GetTile(10, 15);
        var worldTile = original.Map[64 + 10, 128 + 15];

        Span<byte> bufA = stackalloc byte[WorldTile.CanonicalSize];
        Span<byte> bufB = stackalloc byte[WorldTile.CanonicalSize];
        chunkTile.WriteCanonical(bufA);
        worldTile.WriteCanonical(bufB);
        Assert.True(bufA.SequenceEqual(bufB));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ExportingTheSameWorldProducesIdenticalArchiveBytes(int schema)
    {
        var options = new WorldGenerationOptions
        {
            Seed = 1337,
            Width = 512,
            Height = 320,
            Gameplay = new GameplayProfile(),
        };

        var world = WorldGenerator.GenerateDetailed(options);

        using var stream1 = new MemoryStream();
        WorldArchiveWriter.Write(world, stream1, new WorldArchiveExportOptions { ChunkSize = 128, SchemaVersion = schema });
        stream1.Position = 0;
        var package1 = WorldArchiveReader.Read(stream1);

        using var stream2 = new MemoryStream();
        WorldArchiveWriter.Write(world, stream2, new WorldArchiveExportOptions { ChunkSize = 128, SchemaVersion = schema });
        stream2.Position = 0;
        var package2 = WorldArchiveReader.Read(stream2);

        Assert.Equal(stream1.ToArray(), stream2.ToArray());
        Assert.Equal(package1.Manifest.ContentHash, package2.Manifest.ContentHash);

        stream1.Position = 0;
        using var zip = new ZipArchive(stream1, ZipArchiveMode.Read, leaveOpen: true);
        var expectedNames = package1.Manifest.Chunks
            .SelectMany(chunk => chunk.Objects is { } objects
                ? new[] { chunk.TerrainEntry, chunk.GameplayEntry!, objects.Path }
                : new[] { chunk.TerrainEntry, chunk.GameplayEntry! })
            .Concat(["metadata/gameplay.json", "metadata/hydrology.json", WorldArchiveManifest.CollisionEntryName,
                TerrainTraversalRules.ArchiveEntryName, WorldArchiveCatalogueSnapshot.EntryName, "manifest.json"]);
        Assert.Equal(expectedNames, zip.Entries.Select(entry => entry.FullName));
        Assert.All(zip.Entries, entry => Assert.Equal(new DateTime(1980, 1, 1), entry.LastWriteTime.DateTime));
        foreach (var entry in zip.Entries.Where(entry => entry.Name.EndsWith(".json", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open());
            Assert.DoesNotContain('\r', reader.ReadToEnd());
        }
    }

    [Theory]
    [InlineData("seed", "content hash mismatch")]
    [InlineData("heightScale", "content hash mismatch")]
    [InlineData("fingerprintFormatVersion", "fingerprint format is required")]
    public void SchemaTwoReaderRequiresAndChecksTheManifest(string field, string message)
    {
        var options = new WorldGenerationOptions { Width = 64, Height = 64 };
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(WorldGenerator.GenerateDetailed(options), archive, new() { SchemaVersion = 2 });
        archive.Position = 0;
        var package = WorldArchiveReader.Read(archive);
        Assert.Null(package.Manifest.Options.Size);
        Assert.Null(package.Manifest.Options.Gameplay);
        Assert.True(package.VerifyIntegrity(out var integrityError), integrityError);

        EditJsonEntry(archive, "manifest.json", manifest =>
        {
            switch (field)
            {
                case "seed": manifest["options"]!["seed"] = 42; break;
                case "heightScale": manifest["dimensions"]!["heightScale"] = 42; break;
                case "fingerprintFormatVersion": manifest.Remove(field); break;
            }
        });
        var error = Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(archive,
            new WorldArchiveReadOptions { ValidateChecksums = false }));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void ObjectFootprintsMustAgreeWithCollisionEvenWithUpdatedArchiveHashes()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive, new() { SchemaVersion = 2 });
        archive.Position = 0;
        var package = WorldArchiveReader.Read(archive);
        Assert.Contains(package.Chunks.Values, chunk => chunk.Objects.Count > 0);

        using var payload = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var chunk in package.Manifest.Chunks)
        {
            payload.AppendData(Encoding.UTF8.GetBytes(chunk.TerrainSha256));
            payload.AppendData(Encoding.UTF8.GetBytes(chunk.GameplaySha256!));
        }

        archive.Position = 0;
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Update, leaveOpen: true))
        {
            foreach (string path in new[] { "metadata/gameplay.json", "metadata/hydrology.json" })
            {
                using var entry = zip.GetEntry(path)!.Open();
                using var bytes = new MemoryStream();
                entry.CopyTo(bytes);
                payload.AppendData(bytes.ToArray());
            }
            using var collision = zip.GetEntry(WorldArchiveManifest.CollisionEntryName)!.Open();
            var masks = new byte[collision.Length];
            collision.ReadExactly(masks);
            masks[0] ^= (byte)WorldTileCollision.BlocksWalking;
            collision.Position = 0;
            collision.Write(masks);
            package.Manifest.CollisionSha256 = Convert.ToHexString(SHA256.HashData(masks));
        }
        EditJsonEntry(archive, "manifest.json", root =>
        {
            root["collisionSha256"] = package.Manifest.CollisionSha256;
            root["contentHash"] = WorldArchiveManifestContract.ComputeSchemaTwoHash(package.Manifest, payload.GetHashAndReset());
        });
        var error = Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(archive));
        Assert.Contains("Archive object footprints disagree with the collision plane", error.Message);
    }

    [Fact]
    public void ReaderRejectsAChangedLandmarkEvenWithoutIndividualChecksumChecks()
    {
        var options = new WorldGenerationOptions { Gameplay = new GameplayProfile() };
        var world = WorldGenerator.GenerateDetailed(options);
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive);

        EditJsonEntry(archive, "metadata/gameplay.json", metadata =>
        {
            var landmark = metadata["landmark"]!.AsObject();
            landmark["name"] = "Renamed landmark";
            var center = landmark["center"]!.AsObject();
            center["x"] = center["x"]!.GetValue<int>() + 1;
        });

        var failure = Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(archive));
        Assert.Contains("content hash mismatch", failure.Message);

        archive.Position = 0;
        var withoutChecksums = Assert.Throws<InvalidDataException>(() =>
            WorldArchiveReader.Read(archive, new WorldArchiveReadOptions { ValidateChecksums = false }));
        Assert.Contains("content hash mismatch", withoutChecksums.Message);
    }

    [Fact]
    public void ReaderRejectsMissingManifest()
    {
        using var memoryStream = new MemoryStream();
        using (var zip = new ZipArchive(memoryStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("dummy.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("hello");
        }

        memoryStream.Position = 0;
        Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(memoryStream));
    }

    [Theory]
    [InlineData("missing", "complete terrain coverage")]
    [InlineData("right edge", "invalid bounds")]
    [InlineData("far outside", "invalid bounds")]
    [InlineData("overlap", "chunks overlap")]
    public void ReaderRejectsMalformedChunkCoverage(string problem, string message)
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Width = 64, Height = 64 });
        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(world, archive, new WorldArchiveExportOptions { ChunkSize = 32 });

        EditJsonEntry(archive, "manifest.json", manifest =>
        {
            var chunks = manifest["chunks"]!.AsArray();
            switch (problem)
            {
                case "missing":
                    chunks.RemoveAt(1);
                    break;
                case "right edge":
                    chunks[1]!["width"] = 33;
                    break;
                case "far outside":
                    chunks[1]!["tileX"] = int.MaxValue;
                    break;
                case "overlap":
                    chunks[1]!["indexX"] = 0;
                    chunks[1]!["tileX"] = 0;
                    break;
            }
        });

        var failure = Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(archive));
        Assert.Contains(message, failure.Message);
    }

    [Fact]
    public void VersionTwoManifestRejectsMissingOptionsAtEveryLevel()
    {
        var options = new WorldGenerationOptions
        {
            Size = new WorldSize(256, 128, 2),
            Gameplay = new GameplayProfile { RegionCount = 8 },
        };
        var codec = new JsonSerializerOptions { Converters = { new WorldArchiveGenerationOptionsConverter() } };
        var explicitOptions = JsonSerializer.SerializeToNode(options, codec)!.AsObject();
        var restored = explicitOptions.Deserialize<WorldGenerationOptions>(codec)!;
        Assert.Equal(explicitOptions.ToJsonString(), JsonSerializer.Serialize(restored, codec));
        Assert.Equal(options.Gameplay, restored.Gameplay);
        Assert.Equal(options.Size, restored.Size);

        using var archive = new MemoryStream();
        WorldArchiveWriter.Write(WorldGenerator.GenerateDetailed(options with { Gameplay = null }), archive);
        byte[] original = archive.ToArray();

        CheckMissing(null, "options");
        foreach (string name in explicitOptions.Select(field => field.Key))
            CheckMissing("options", name);
        foreach (string parent in new[] { "size", "gameplay" })
        {
            foreach (string name in explicitOptions[parent]!.AsObject().Select(field => field.Key))
                CheckMissing(parent, name);
        }

        void CheckMissing(string? parent, string name)
        {
            using var modified = new MemoryStream();
            modified.Write(original);
            EditJsonEntry(modified, "manifest.json", manifest =>
            {
                manifest["schemaVersion"] = 2;
                manifest["options"] = explicitOptions.DeepClone();
                var target = parent switch
                {
                    null => manifest,
                    "options" => manifest["options"]!.AsObject(),
                    _ => manifest["options"]![parent]!.AsObject(),
                };
                Assert.True(target.Remove(name));
            });
            var error = Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(modified));
            Assert.Contains($"'{name}' is required", error.Message);
        }
    }

    [Fact]
    public void ReaderRejectsNewerSchemaVersion()
    {
        var options = new WorldGenerationOptions { Width = 64, Height = 64, Gameplay = null };
        var world = WorldGenerator.GenerateDetailed(options);

        using var memoryStream = new MemoryStream();
        WorldArchiveWriter.Write(world, memoryStream, new WorldArchiveExportOptions { ChunkSize = 64 });

        // Modify manifest in-place to schema version 99
        memoryStream.Position = 0;
        using (var zip = new ZipArchive(memoryStream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var manifestEntry = zip.GetEntry("manifest.json")!;
            WorldArchiveManifest manifest;
            using (var stream = manifestEntry.Open())
            {
                manifest = JsonSerializer.Deserialize<WorldArchiveManifest>(stream, TestJsonOptions)!;
            }

            manifest.SchemaVersion = 99;
            manifestEntry.Delete();

            var newEntry = zip.CreateEntry("manifest.json");
            using (var stream = newEntry.Open())
            {
                JsonSerializer.Serialize(stream, manifest, TestJsonOptions);
            }
        }

        memoryStream.Position = 0;
        Assert.Throws<NotSupportedException>(() => WorldArchiveReader.Read(memoryStream));
    }

    [Fact]
    public void ReaderRejectsCorruptedChunkChecksum()
    {
        var options = new WorldGenerationOptions { Width = 64, Height = 64, Gameplay = null };
        var world = WorldGenerator.GenerateDetailed(options);

        using var memoryStream = new MemoryStream();
        WorldArchiveWriter.Write(world, memoryStream, new WorldArchiveExportOptions { ChunkSize = 64 });

        // Tamper with chunk 0000_0000/terrain.bin
        memoryStream.Position = 0;
        using (var zip = new ZipArchive(memoryStream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var chunkEntry = zip.GetEntry("chunks/0000_0000/terrain.bin")!;
            byte[] bytes = new byte[chunkEntry.Length];
            using (var stream = chunkEntry.Open())
            {
                stream.ReadExactly(bytes);
            }

            bytes[0] ^= 0xFF; // flip bits
            chunkEntry.Delete();

            var tamperedEntry = zip.CreateEntry("chunks/0000_0000/terrain.bin");
            using (var stream = tamperedEntry.Open())
            {
                stream.Write(bytes);
            }
        }

        memoryStream.Position = 0;
        Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(memoryStream, new WorldArchiveReadOptions { ValidateChecksums = true }));
    }

    [Fact]
    public void ReaderRejectsUnsafePathTraversal()
    {
        var manifest = new WorldArchiveManifest
        {
            SchemaVersion = 1,
            Dimensions = new WorldArchiveDimensions { Width = 64, Height = 64, ChunkSize = 64, ChunksX = 1, ChunksY = 1 },
            Chunks =
            [
                new WorldArchiveChunkInfo
                {
                    IndexX = 0,
                    IndexY = 0,
                    Width = 64,
                    Height = 64,
                    TerrainEntry = "../../unsafe_path/terrain.bin",
                }
            ],
        };

        using var memoryStream = new MemoryStream();
        using (var zip = new ZipArchive(memoryStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var manifestEntry = zip.CreateEntry("manifest.json");
            using var stream = manifestEntry.Open();
            JsonSerializer.Serialize(stream, manifest, TestJsonOptions);
        }

        memoryStream.Position = 0;
        Assert.Throws<InvalidDataException>(() => WorldArchiveReader.Read(memoryStream));
    }

    [Fact]
    public void ExportReportsProgressAccuratelyAcrossChunksAndMetadata()
    {
        var options = new WorldGenerationOptions
        {
            Seed = 1337,
            Width = 512,
            Height = 320,
            Gameplay = new GameplayProfile(),
        };

        var world = WorldGenerator.GenerateDetailed(options);
        var reports = new List<WorldArchiveExportProgress>();
        var progress = new Progress<WorldArchiveExportProgress>(reports.Add);

        using var memoryStream = new MemoryStream();
        WorldArchiveWriter.Write(world, memoryStream, new WorldArchiveExportOptions
        {
            ChunkSize = 128, // 512x320 with chunk size 128 -> 4x3 = 12 chunks
        }, progress);

        // Progress reports: initial chunks (0/12), chunk 1..12, then metadata (12/12)
        Assert.NotEmpty(reports);
        Assert.Contains(reports, r => r.Phase == "chunks" && r.CompletedChunks == 0 && r.TotalChunks == 12);
        Assert.Contains(reports, r => r.Phase == "chunks" && r.CompletedChunks == 12 && r.TotalChunks == 12);
        Assert.Contains(reports, r => r.Phase == "metadata" && r.CompletedChunks == 12 && r.TotalChunks == 12);
    }

    [Fact]
    public void VerifyIntegritySucceedsOnStagedWorldArchive()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
        {
            Seed = 1337,
            Width = 512,
            Height = 320,
            Shape = ContinentShape.Continent,
            Gameplay = new GameplayProfile(),
        });
        string path = Path.Combine(Path.GetTempPath(), $"world-1337-{Guid.NewGuid():N}.pworld");
        try
        {
            WorldArchiveWriter.WriteToFile(world, path);
            var package = WorldArchiveReader.ReadFromFile(path);

            Assert.True(package.VerifyIntegrity(out string? error), error);
            Assert.Equal(512, package.Map.Width);
            Assert.Equal(320, package.Map.Height);
            Assert.NotNull(package.Gameplay);
            Assert.NotNull(package.Hydrology);
            Assert.Equal(4, package.Gameplay.Landings.Count);
            Assert.Equal(3, package.Gameplay.Landmarks.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

