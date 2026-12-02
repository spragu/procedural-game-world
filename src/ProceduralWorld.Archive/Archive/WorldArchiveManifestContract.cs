using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.Archive;

internal static class WorldArchiveManifestContract
{
    public static JsonSerializerOptions SchemaTwoJson { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(), new WorldArchiveGenerationOptionsConverter() },
    };

    public static string ComputeSchemaTwoHash(WorldArchiveManifest manifest, byte[] payloadDigest)
    {
        // The manifest holds the optional collision and snapshot digests. The snapshot
        // binds the traversal table. Chunk hashes and raw metadata also enter the payload digest.
        string recordedHash = manifest.ContentHash;
        try
        {
            manifest.ContentHash = string.Empty;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData("pworld-schema-2\0"u8);
            hash.AppendData(payloadDigest);
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(manifest, SchemaTwoJson));
            return WorldArchiveHash.Hex(hash.GetHashAndReset());
        }
        finally
        {
            manifest.ContentHash = recordedHash;
        }
    }
}
