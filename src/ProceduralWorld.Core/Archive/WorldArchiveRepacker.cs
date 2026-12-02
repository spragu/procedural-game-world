using System.IO.Compression;

namespace ProceduralWorld.Core.Archive;

public static class WorldArchiveRepacker
{
    public static void Repack(string sourcePath, string outputPath, string entryName, string payloadPath)
    {
        WorldArchiveDataReader.ValidateSafeZipEntryPath(entryName);
        if (entryName.EndsWith('/')) throw new ArgumentException("Expected a file entry name.", nameof(entryName));

        string destination = Path.GetFullPath(outputPath);
        if (File.Exists(destination)) throw new IOException($"Output file already exists: '{destination}'.");

        using var source = ZipFile.OpenRead(sourcePath);
        long limit = new WorldArchiveReadOptions().MaxTotalUncompressedBytes;
        var sourceEntries = WorldArchiveDataReader.ValidateEntries(source, limit, CancellationToken.None);
        if (!sourceEntries.TryGetValue("manifest.json", out var manifest))
            throw new InvalidDataException("World archive does not contain 'manifest.json'.");
        if (WorldArchiveDataReader.ReadManifest(manifest).SchemaVersion != WorldArchiveManifest.LegacySchemaVersion)
            throw new InvalidDataException("Entry repacking supports schema 1 archives. Schema 2 binds its entries to the manifest.");

        using var payload = File.OpenRead(payloadPath);
        long unchangedBytes = source.Entries.Sum(entry => entry.FullName == entryName ? 0L : entry.Length);
        if (payload.Length > limit - unchangedBytes)
            throw new InvalidDataException("Repacked archive would exceed the total uncompressed size allowance.");

        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".pworld-repack-{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            using (var output = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                output.Comment = source.Comment;
                foreach (var entry in source.Entries)
                {
                    var copy = output.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                    copy.LastWriteTime = entry.LastWriteTime;
                    copy.ExternalAttributes = entry.ExternalAttributes;
                    copy.Comment = entry.Comment;
                    using var target = copy.Open();
                    if (entry.FullName == entryName)
                    {
                        payload.CopyTo(target);
                    }
                    else
                    {
                        using var original = entry.Open();
                        original.CopyTo(target);
                    }
                }
                if (!sourceEntries.ContainsKey(entryName))
                {
                    var entry = output.CreateEntry(entryName, CompressionLevel.Optimal);
                    entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var target = entry.Open();
                    payload.CopyTo(target);
                }
            }
            File.Move(temporary, destination);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
