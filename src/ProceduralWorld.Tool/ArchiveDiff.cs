using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Tool;

internal static class ArchiveDiff
{
    internal static void Run(string beforePath, string afterPath, string? heatmap, CancellationToken token)
    {
        if (heatmap is not null && new[] { beforePath, afterPath }.Any(path =>
                Path.GetFullPath(path).Equals(Path.GetFullPath(heatmap), StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("The heat map and input archives must use distinct files.");

        using var beforeZip = ZipFile.OpenRead(beforePath);
        using var afterZip = ZipFile.OpenRead(afterPath);
        var before = Read(beforeZip, token);
        var after = Read(afterZip, token);

        Console.WriteLine($"Grid: {before.Map.Width}x{before.Map.Height} at {before.Map.Scale.TileSize} units → " +
            $"{after.Map.Width}x{after.Map.Height} at {after.Map.Scale.TileSize} units.");
        CompareTiles(before, after, heatmap, token);
        CompareRecords("Gameplay", before.Gameplay, after.Gameplay);
        CompareRecords("Road network", before.Gameplay?.RoadNetwork, after.Gameplay?.RoadNetwork);
        CompareRecords("Hydrology", before.Hydrology, after.Hydrology);
        CompareRecords("Catalogue", before.CatalogueSnapshot, after.CatalogueSnapshot);
        PrintChanges("Objects", Objects(before), Objects(after), "object");
        PrintChanges("Entries", EntryHashes(beforeZip, token), EntryHashes(afterZip, token), "entry");
    }

    private static WorldArchiveData Read(ZipArchive archive, CancellationToken token)
    {
        var data = WorldArchiveDataReader.Read(archive, cancellationToken: token);
        if (!string.Equals(WorldFingerprint.Compute(data.Map, token),
                data.Manifest.Fingerprint, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Archive terrain fingerprint mismatch.");
        return data;
    }

    private static void CompareTiles(WorldArchiveData before, WorldArchiveData after, string? heatmap, CancellationToken token)
    {
        int width = Math.Max(before.Map.Width, after.Map.Width);
        int height = Math.Max(before.Map.Height, after.Map.Height);
        int stride = Math.Max(1, (Math.Max(width, height) + 1023) / 1024);
        int imageWidth = (width + stride - 1) / stride;
        int imageHeight = (height + stride - 1) / stride;
        byte[]? marks = heatmap is null ? null : new byte[imageWidth * imageHeight];
        int terrainCount = 0, gameplayCount = 0, added = 0, removed = 0, changed = 0;
        for (int y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                bool hasBefore = x < before.Map.Width && y < before.Map.Height;
                bool hasAfter = x < after.Map.Width && y < after.Map.Height;
                if (!hasBefore && !hasAfter) continue;
                byte mark;
                if (!hasBefore || !hasAfter)
                {
                    if (hasAfter) added++;
                    else removed++;
                    mark = hasAfter ? (byte)4 : (byte)8;
                }
                else
                {
                    bool terrain = TerrainChanged(before.Map[x, y], after.Map[x, y]);
                    bool gameplay = GameplayAt(before, x, y) != GameplayAt(after, x, y);
                    if (terrain) terrainCount++;
                    if (gameplay) gameplayCount++;
                    if (terrain || gameplay) changed++;
                    mark = (byte)((terrain ? 1 : 0) | (gameplay ? 2 : 0));
                }
                if (marks is not null)
                    marks[y / stride * imageWidth + x / stride] |= mark;
            }
        }
        Console.WriteLine($"Tiles: {changed} changed ({terrainCount} terrain, {gameplayCount} gameplay), " +
            $"{added} added, {removed} removed.");
        if (marks is null) return;
        var pixels = new byte[marks.Length * 4];
        for (int index = 0; index < marks.Length; index++)
        {
            (int red, int green, int blue) = marks[index] switch
            {
                0 => (21, 35, 44),
                1 => (247, 133, 53),
                2 => (48, 187, 227),
                4 => (63, 208, 113),
                8 => (219, 64, 105),
                _ => (248, 229, 145),
            };
            int p = index * 4;
            pixels[p] = (byte)red;
            pixels[p + 1] = (byte)green;
            pixels[p + 2] = (byte)blue;
            pixels[p + 3] = 255;
        }
        WorldImage.WriteBitmap(heatmap!, imageWidth, imageHeight, pixels);
        Console.WriteLine($"Heat map: {Path.GetFullPath(heatmap!)} (orange terrain, blue gameplay, green added, red removed, gold several changes).");
    }

    private static bool TerrainChanged(WorldTile before, WorldTile after) =>
        before.Biome != after.Biome || before.ElevationSample != after.ElevationSample ||
        before.Temperature != after.Temperature || before.Moisture != after.Moisture ||
        before.RiverFlow != after.RiverFlow || before.DangerSample != after.DangerSample ||
        before.ShoreDistance != after.ShoreDistance || before.Slope != after.Slope;

    private static (ushort Clearance, int Area, ushort Region, GameplayReservation Reservation, WorldTileCollision Collision)?
        GameplayAt(WorldArchiveData data, int x, int y)
    {
        if (data.Gameplay is null) return null;
        int chunkSize = data.Manifest.Dimensions.ChunkSize;
        var chunk = data.Chunks[(x / chunkSize, y / chunkSize)];
        int index = (y - chunk.TileY) * chunk.Width + x - chunk.TileX;
        var gameplay = chunk.Gameplay!;
        var collision = data.Collision.IsEmpty ? WorldTileCollision.None : data.Collision.Span[y * data.Map.Width + x];
        return (gameplay.ClearanceSteps[index], gameplay.ConnectedAreas[index], gameplay.Regions[index],
            gameplay.Reservations[index], collision);
    }

    private static void CompareRecords<T>(string label, T? before, T? after) where T : class =>
        PrintChanges(label, Records(before), Records(after), "record", JsonElement.DeepEquals);

    private static Dictionary<string, JsonElement> Records<T>(T? value) where T : class
    {
        var records = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (value is null) return records;
        var json = JsonSerializer.SerializeToElement(value, CliJson.Options);
        foreach (var field in json.EnumerateObject())
        {
            // Road network lists are matched independently using their node and road identities.
            if (value is GameplayMetadataDto && field.Name == "roadNetwork") continue;
            if (field.Value.ValueKind != JsonValueKind.Array)
            {
                records.Add(field.Name, field.Value);
                continue;
            }
            int index = 0;
            foreach (var item in field.Value.EnumerateArray())
            {
                string key = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out var id)
                    ? $"{field.Name}/id:{id}"
                    : $"{field.Name}/{index}";
                if (!records.TryAdd(key, item))
                    records.Add($"{key}@{index}", item);
                index++;
            }
        }
        return records;
    }

    private static Dictionary<string, (string Archetype, WorldArchiveObject Placement)> Objects(WorldArchiveData data) =>
        data.Objects.ToDictionary(item => FormattableString.Invariant($"{item.Record.StableId:X16}"),
            item => (item.Archetype.Id, item.Record with { ArchetypeIndex = 0 }), StringComparer.Ordinal);

    private static Dictionary<string, string> EntryHashes(ZipArchive archive, CancellationToken token)
    {
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            using var stream = entry.Open();
            hashes.Add(entry.FullName, Convert.ToHexString(SHA256.HashData(stream)));
        }
        return hashes;
    }

    private static void PrintChanges<T>(string label, Dictionary<string, T> before, Dictionary<string, T> after,
        string noun, Func<T, T, bool>? equal = null)
    {
        equal ??= EqualityComparer<T>.Default.Equals;
        var added = after.Keys.Except(before.Keys).Order(StringComparer.Ordinal).ToArray();
        var removed = before.Keys.Except(after.Keys).Order(StringComparer.Ordinal).ToArray();
        var changed = before.Keys.Intersect(after.Keys).Where(key => !equal(before[key], after[key]))
            .Order(StringComparer.Ordinal).ToArray();
        Console.WriteLine($"{label}: {added.Length} added, {removed.Length} removed, {changed.Length} changed.");
        foreach (string key in added) Console.WriteLine($"  Added {noun}: {key}");
        foreach (string key in removed) Console.WriteLine($"  Removed {noun}: {key}");
        foreach (string key in changed) Console.WriteLine($"  Changed {noun}: {key}");
    }
}
