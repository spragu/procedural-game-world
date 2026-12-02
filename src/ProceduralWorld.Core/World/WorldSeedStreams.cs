using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ProceduralWorld.Core.World;

internal static class WorldSeedStreams
{
    public static int Noise(WorldGenerationOptions options, string stream, int legacyOffset) =>
        options.SeedStreams == SeedStreamVersion.LegacyOffsets
            ? unchecked(options.Seed + legacyOffset)
            : unchecked((int)Derive(options.Seed, stream));

    public static ulong Stream(WorldGenerationOptions options, string stream, ulong legacySeed) =>
        options.SeedStreams == SeedStreamVersion.LegacyOffsets ? legacySeed : Derive(options.Seed, stream);

    internal static ulong Derive(int seed, string stream)
    {
        Span<byte> input = stackalloc byte[sizeof(int) + Encoding.UTF8.GetByteCount(stream)];
        BinaryPrimitives.WriteInt32LittleEndian(input, seed);
        Encoding.UTF8.GetBytes(stream, input[sizeof(int)..]);
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(input, digest);
        return BinaryPrimitives.ReadUInt64LittleEndian(digest);
    }
}
