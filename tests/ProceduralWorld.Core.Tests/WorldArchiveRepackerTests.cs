using System.IO.Compression;
using System.Security.Cryptography;
using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldArchiveRepackerTests
{
    [Fact]
    public void AddingAndReplacingAnEntryPreservesEveryOtherEntry()
    {
        var directory = Directory.CreateTempSubdirectory("pworld-repack-");
        try
        {
            string source = Path.Combine(directory.FullName, "original.pworld");
            string added = Path.Combine(directory.FullName, "added.pworld");
            string replaced = Path.Combine(directory.FullName, "replaced.pworld");
            string payload = Path.Combine(directory.FullName, "payload.json");
            const string entryName = "metadata/extension.json";
            var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Width = 64, Height = 64 });
            using (var stream = File.Create(source)) WorldArchiveWriter.Write(world, stream);
            byte[] original = File.ReadAllBytes(source);
            var before = EntryHashes(source);

            File.WriteAllText(payload, "{\"version\":1}");
            WorldArchiveRepacker.Repack(source, added, entryName, payload);
            var afterAdding = EntryHashes(added);
            Assert.Equal(before.Count + 1, afterAdding.Count);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(payload))), afterAdding[entryName]);
            Assert.Equal(before.OrderBy(entry => entry.Key), afterAdding.Where(entry => entry.Key != entryName).OrderBy(entry => entry.Key));

            File.WriteAllText(payload, "{\"version\":2}");
            WorldArchiveRepacker.Repack(added, replaced, entryName, payload);
            var afterReplacing = EntryHashes(replaced);
            Assert.Equal(afterAdding.Count, afterReplacing.Count);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(payload))), afterReplacing[entryName]);
            Assert.Equal(before.OrderBy(entry => entry.Key), afterReplacing.Where(entry => entry.Key != entryName).OrderBy(entry => entry.Key));

            Assert.Throws<IOException>(() => WorldArchiveRepacker.Repack(source, source, entryName, payload));
            Assert.Equal(original, File.ReadAllBytes(source));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static Dictionary<string, string> EntryHashes(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            hashes.Add(entry.FullName, Convert.ToHexString(SHA256.HashData(stream)));
        }
        return hashes;
    }
}
