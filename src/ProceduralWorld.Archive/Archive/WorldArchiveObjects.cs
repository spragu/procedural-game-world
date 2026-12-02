using System.Buffers.Binary;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Archive;

/// <summary>An object anchored in world coordinates. Its archetype index belongs to this archive.</summary>
public readonly record struct WorldArchiveObject(ulong StableId, ushort ArchetypeIndex, float WorldX, float WorldZ,
    float RotationDegrees, float Scale, ushort Variant);

public sealed record WorldArchivePlacedObject(WorldArchiveObject Record, WorldArchiveObstacleDefinition Archetype,
    IReadOnlyList<int> FootprintTiles);

public sealed record WorldArchiveObjectEntry(
    [property: JsonRequired] string Path,
    [property: JsonRequired] int Count,
    [property: JsonRequired] string Sha256);

internal static class WorldArchiveObjects
{
    internal const int RecordSize = 28;
    internal static int ChunkCoordinate(float coordinate, float tileSize, int chunkSize) =>
        checked((int)Math.Floor(coordinate / ((double)tileSize * chunkSize)));
    private const WorldTileCollision KnownCollision = WorldTileCollision.BlocksWalking |
        WorldTileCollision.BlocksBullets | WorldTileCollision.BlocksSight;

    internal static ulong ComputeId(string archetypeId, float worldX, float worldZ)
    {
        // FNV-1a over the stable ASCII archetype ID, a zero separator and the two binary32 samples.
        // Archive-local indices and art variants can change without changing the object identity.
        const ulong prime = 1099511628211UL;
        ulong hash = 14695981039346656037UL;
        foreach (char value in archetypeId)
            hash = unchecked((hash ^ value) * prime);
        hash = unchecked(hash * prime);

        Span<byte> coordinates = stackalloc byte[8];
        WriteFloat(coordinates, worldX);
        WriteFloat(coordinates[4..], worldZ);
        foreach (byte value in coordinates)
            hash = unchecked((hash ^ value) * prime);
        return hash;
    }

    internal static byte[] Encode(IReadOnlyList<WorldArchiveObject> objects)
    {
        var bytes = new byte[checked(objects.Count * RecordSize)];
        for (int index = 0; index < objects.Count; index++)
        {
            var item = objects[index];
            var record = bytes.AsSpan(index * RecordSize, RecordSize);
            BinaryPrimitives.WriteUInt64LittleEndian(record, item.StableId);
            BinaryPrimitives.WriteUInt16LittleEndian(record[8..], item.ArchetypeIndex);
            WriteFloat(record[10..], item.WorldX);
            WriteFloat(record[14..], item.WorldZ);
            WriteFloat(record[18..], item.RotationDegrees);
            WriteFloat(record[22..], item.Scale);
            BinaryPrimitives.WriteUInt16LittleEndian(record[26..], item.Variant);
        }
        return bytes;
    }

    internal static WorldArchiveObject[] Decode(ReadOnlySpan<byte> bytes, WorldArchiveChunkInfo chunk,
        WorldArchiveDimensions dims, IReadOnlyDictionary<ushort, WorldArchiveObstacleDefinition> definitions)
    {
        var objects = new WorldArchiveObject[bytes.Length / RecordSize];
        var ids = new HashSet<ulong>();
        for (int index = 0; index < objects.Length; index++)
        {
            var record = bytes.Slice(index * RecordSize, RecordSize);
            var item = new WorldArchiveObject(BinaryPrimitives.ReadUInt64LittleEndian(record),
                BinaryPrimitives.ReadUInt16LittleEndian(record[8..]), ReadFloat(record[10..]), ReadFloat(record[14..]),
                ReadFloat(record[18..]), ReadFloat(record[22..]), BinaryPrimitives.ReadUInt16LittleEndian(record[26..]));
            if (!definitions.TryGetValue(item.ArchetypeIndex, out var definition) ||
                !ValidPlacement(item, definition, dims, chunk) || !ids.Add(item.StableId))
                throw new InvalidDataException($"Invalid object record {index} in chunk ({chunk.IndexX}, {chunk.IndexY}).");
            objects[index] = item;
        }
        return objects;
    }

    internal static void RequireMatchingCollision(WorldMap map, ReadOnlySpan<WorldTileCollision> collision,
        IEnumerable<WorldArchiveObject> objects, IReadOnlyDictionary<ushort, WorldArchiveObstacleDefinition> definitions,
        CancellationToken cancellationToken, List<WorldArchivePlacedObject>? placements = null)
    {
        var baked = new WorldTileCollision[map.TileCount];
        var footprint = new List<int>();
        var ids = new HashSet<ulong>();
        foreach (var item in objects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ids.Add(item.StableId))
                throw new InvalidDataException("Archive object IDs must be unique in the world.");
            var definition = definitions[item.ArchetypeIndex];
            bool valid = definition.Structure is { } structure
                ? WorldObstacleRaster.RasterizeStructure(item.WorldX, item.WorldZ, item.RotationDegrees, structure.CellSize,
                    structure.Columns, structure.Rows, structure.OccupiedCells, map, map.Scale, footprint)
                : WorldObstacleRaster.Rasterize(item.WorldX, item.WorldZ, item.Scale, item.RotationDegrees,
                    definition.Shape == "circle", definition.Width, definition.Depth, map, map.Scale, footprint);
            if (!valid)
                throw new InvalidDataException($"Archive object {item.StableId} has a footprint outside the world or its raster.");
            var flags = CollisionFor(definition);
            foreach (int tile in footprint)
                baked[tile] |= flags;
            placements?.Add(new(item, definition, footprint.ToArray()));
        }
        if (collision.Length != baked.Length)
            throw new InvalidDataException("Archive object records require a full collision plane.");
        for (int index = 0; index < baked.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (baked[index] != (collision[index] & KnownCollision))
                throw new InvalidDataException($"Archive object footprints disagree with the collision plane at tile {index}.");
        }
    }

    internal static WorldTileCollision CollisionFor(WorldArchiveObstacleDefinition definition) => definition.Collision switch
    {
        "solid" => KnownCollision,
        "low" => WorldTileCollision.BlocksWalking,
        "concealment" => WorldTileCollision.BlocksSight,
        _ => WorldTileCollision.None,
    };

    private static bool ValidPlacement(WorldArchiveObject item, WorldArchiveObstacleDefinition definition,
        WorldArchiveDimensions dims, WorldArchiveChunkInfo chunk)
    {
        float tileSize = dims.TileSize;
        return float.IsFinite(item.WorldX) && float.IsFinite(item.WorldZ) &&
            item.WorldX >= 0f && item.WorldX < dims.Width * (double)tileSize &&
            item.WorldZ >= 0f && item.WorldZ < dims.Height * (double)tileSize &&
            ChunkCoordinate(item.WorldX, tileSize, dims.ChunkSize) == chunk.IndexX &&
            ChunkCoordinate(item.WorldZ, tileSize, dims.ChunkSize) == chunk.IndexY &&
            float.IsFinite(item.Scale) && item.Scale > 0f && (definition.Structure is null || item.Scale == 1f) &&
            item.Variant < definition.Variants && ValidRotation(item.RotationDegrees, definition.Rotation) &&
            item.StableId == ComputeId(definition.Id, item.WorldX, item.WorldZ);
    }

    private static bool ValidRotation(float rotation, string kind) => kind switch
    {
        "fixed" => rotation == 0f,
        "quarter-turns" => rotation is 0f or 90f or 180f or 270f,
        "free" => rotation is >= 0f and < 360f,
        _ => false,
    };

    private static float ReadFloat(ReadOnlySpan<byte> bytes) =>
        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes));

    private static void WriteFloat(Span<byte> bytes, float value) =>
        BinaryPrimitives.WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(value));
}
