using System.Buffers;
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
            return Hash(JsonSerializer.SerializeToUtf8Bytes(manifest, SchemaTwoJson), payloadDigest);
        }
        finally
        {
            manifest.ContentHash = recordedHash;
        }
    }

    public static string ReadSchemaTwoHash(WorldArchiveManifest manifest, byte[] payloadDigest, ReadOnlyMemory<byte> source)
    {
        string original = Hash(CanonicalManifest(source), payloadDigest);
        if (string.Equals(original, manifest.ContentHash, StringComparison.OrdinalIgnoreCase)) return original;

        // Earlier readers accepted typed manifests written in another property order.
        return ComputeSchemaTwoHash(manifest, payloadDigest);
    }

    public static byte[] CanonicalManifest(ReadOnlyMemory<byte> source)
    {
        // Preserve the exact decimal tokens exported by the producer. Reformatting a
        // binary32 value can produce a different, equally valid token on another runtime.
        using var document = JsonDocument.Parse(source);
        var buffer = new ArrayBufferWriter<byte>(source.Length);
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        bool foundHash = false;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.NameEquals("contentHash"))
            {
                if (foundHash || property.Value.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException("Archive manifest needs one content hash string.");
                foundHash = true;
                writer.WriteString("contentHash", string.Empty);
            }
            else
            {
                // JsonProperty.WriteTo retains the original number lexemes.
                property.WriteTo(writer);
            }
        }
        if (!foundHash) throw new InvalidDataException("Archive manifest is missing its content hash.");
        writer.WriteEndObject();
        writer.Flush();
        return buffer.WrittenSpan.ToArray();
    }

    private static string Hash(byte[] manifest, byte[] payloadDigest)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("pworld-schema-2\0"u8);
        hash.AppendData(payloadDigest);
        hash.AppendData(manifest);
        return WorldArchiveHash.Hex(hash.GetHashAndReset());
    }
}
