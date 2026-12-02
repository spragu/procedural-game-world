using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Tool;

internal sealed class WorldIndex
{
    private static readonly JsonSerializerOptions Json = new(CliJson.Options)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };
    private readonly string _directory;

    internal WorldIndex(string path)
    {
        IndexPath = Path.GetFullPath(path);
        _directory = Path.GetDirectoryName(IndexPath)!;
    }

    internal string IndexPath { get; }

    internal void Install(string pendingArchive, string destination, WorldArchivePackage archive,
        WorldRecipe recipe, string? recipePath, CancellationToken token)
    {
        Directory.CreateDirectory(_directory);
        using var indexLock = Lock(token);
        var index = Read();
        string relativeArchive = Relative(destination);
        string sha256;
        using (var stream = File.OpenRead(pendingArchive))
            sha256 = Convert.ToHexStringLower(SHA256.HashData(stream));
        string thumbnails = Path.Combine(_directory, Path.GetFileNameWithoutExtension(IndexPath) + "-thumbnails");
        Directory.CreateDirectory(thumbnails);
        string thumbnail = Path.Combine(thumbnails, sha256 + ".bmp");
        SaveThumbnail(archive, thumbnail);

        var entry = new WorldIndexEntry(relativeArchive, recipe, recipePath is null ? null : Relative(recipePath),
            archive.Manifest.Fingerprint, archive.Manifest.ContentHash, sha256, archive.Gameplay?.Quality, Relative(thumbnail));
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        index.Worlds.RemoveAll(item => pathComparer.Equals(item.Archive, relativeArchive));
        index.Worlds.Add(entry);
        index.Worlds.Sort((left, right) => StringComparer.Ordinal.Compare(left.Archive, right.Archive));
        string pendingIndex = IndexPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(pendingIndex, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, index, Json);
                stream.WriteByte((byte)'\n');
            }
            token.ThrowIfCancellationRequested();
            File.Move(pendingArchive, destination, overwrite: true);
            File.Move(pendingIndex, IndexPath, overwrite: true);
        }
        finally
        {
            File.Delete(pendingIndex);
        }
    }

    private string Relative(string path) =>
        Path.GetRelativePath(_directory, Path.GetFullPath(path)).Replace(Path.DirectorySeparatorChar, '/');

    private FileStream Lock(CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(IndexPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 100)
            {
                token.WaitHandle.WaitOne(50);
            }
        }
    }

    private WorldIndexDocument Read()
    {
        if (!File.Exists(IndexPath)) return new WorldIndexDocument(1, []);
        using var stream = File.OpenRead(IndexPath);
        var document = JsonSerializer.Deserialize<WorldIndexDocument>(stream, Json);
        if (document is not { Version: 1, Worlds: not null } || document.Worlds.Any(entry => entry is null || string.IsNullOrEmpty(entry.Archive)))
            throw new InvalidDataException("Expected a version 1 world index.");
        return document;
    }

    private static void SaveThumbnail(WorldArchivePackage archive, string output)
    {
        if (File.Exists(output)) return;
        var region = RenderRegion.Overview(archive.Map, 240);
        var rgba = WorldRenderer.RenderRgba(archive.Map, new RenderOptions
        {
            Region = region, Gameplay = archive.Gameplay, ShowDangerTint = false,
        });
        string pending = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WorldImage.WriteBitmap(pending, region.PixelWidth, region.PixelHeight, rgba);
            File.Move(pending, output, overwrite: true);
        }
        finally
        {
            File.Delete(pending);
        }
    }

    private sealed record WorldIndexDocument(int Version, List<WorldIndexEntry> Worlds);

    private sealed record WorldIndexEntry(string Archive, WorldRecipe Recipe, string? RecipePath, string Fingerprint,
        string ContentHash, string ArchiveSha256, GameplayQualityReport? Quality, string Thumbnail);
}
