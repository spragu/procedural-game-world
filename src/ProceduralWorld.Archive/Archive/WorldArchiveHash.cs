using System.Security.Cryptography;

namespace ProceduralWorld.Core.Archive;

internal static class WorldArchiveHash
{
    internal static string Sha256(ReadOnlySpan<byte> bytes)
    {
        using var hash = SHA256.Create();
        Span<byte> result = stackalloc byte[32];
        if (!hash.TryComputeHash(bytes, result, out _))
            throw new CryptographicException("Unable to compute the archive checksum.");
        return Hex(result);
    }

    internal static string Hex(ReadOnlySpan<byte> bytes)
    {
        Span<char> characters = stackalloc char[bytes.Length * 2];
        const string digits = "0123456789ABCDEF";
        for (int index = 0; index < bytes.Length; index++)
        {
            characters[2 * index] = digits[bytes[index] >> 4];
            characters[2 * index + 1] = digits[bytes[index] & 15];
        }
        return new string(characters);
    }
}
