using System.Buffers.Binary;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Archive;

public sealed record WorldArchivePlane(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Type,
    [property: JsonRequired] int Width,
    [property: JsonRequired] int Height,
    [property: JsonRequired] string Encoding,
    [property: JsonRequired] bool Required);

internal sealed class WorldArchivePlaneLayout
{
    private readonly record struct Field(string Name, string Type, int Offset);
    private readonly record struct Plane(WorldArchivePlane Description, int BytesPerSample, int CanonicalOffset);
    private readonly Plane[] _planes;
    private readonly int _mapWidth;
    private readonly int _mapHeight;
    private readonly int _canonicalSize;

    private static readonly Field[] TerrainFields =
    [
        new("biome", "uint8", 0),
        new("temperature", "uint8", 1),
        new("moisture", "uint8", 2),
        new("riverFlow", "uint8", 3),
        new("danger", "uint8", 4),
        new("elevation", "uint16", 5),
        new("shoreDistance", "uint16", 7),
        new("slope", "uint16", 9),
    ];

    private static readonly Field[] RuntimeTerrainFields =
    [
        new("biome", "uint8", 0),
        new("danger", "uint8", 4),
        new("displayElevation", "uint8", 6),
    ];

    private static Field[] GameplayFields(int canonicalSize) =>
    [
        new("clearance", "uint16", 0),
        new("connectedArea", "int32", 2),
        new("region", "uint16", 6),
        new("reservations", canonicalSize == GameplayChunkData.CompactTileSize ? "uint8" : "uint16", GameplayChunkData.ReservationOffset),
    ];

    internal static WorldArchivePlaneLayout? Terrain(WorldArchiveDimensions dims, IReadOnlyList<WorldArchivePlane>? planes, bool runtimeOnly = false) =>
        planes is null ? null : new(dims, planes, runtimeOnly ? RuntimeTerrainFields : TerrainFields, WorldTile.CanonicalSize);

    internal static WorldArchivePlaneLayout? Gameplay(WorldArchiveDimensions dims, IReadOnlyList<WorldArchivePlane>? planes, int canonicalSize) =>
        planes is null ? null : new(dims, planes, GameplayFields(canonicalSize), canonicalSize);

    internal static WorldArchivePlane[] DescribeTerrain(WorldArchiveDimensions dims, bool runtimeOnly = false) =>
        Describe(dims, runtimeOnly ? RuntimeTerrainFields : TerrainFields);
    internal static WorldArchivePlane[] DescribeGameplay(WorldArchiveDimensions dims, int canonicalSize) =>
        Describe(dims, GameplayFields(canonicalSize));

    private static WorldArchivePlane[] Describe(WorldArchiveDimensions dims, Field[] fields) =>
        fields.Select(field => new WorldArchivePlane(field.Name, field.Type, dims.Width, dims.Height, "delta", true)).ToArray();

    private WorldArchivePlaneLayout(WorldArchiveDimensions dims, IReadOnlyList<WorldArchivePlane> planes, Field[] fields, int canonicalSize)
    {
        _mapWidth = dims.Width;
        _mapHeight = dims.Height;
        _canonicalSize = canonicalSize;
        if (planes.Count < fields.Length || planes.Count > 32)
            throw new InvalidDataException("Archive has an invalid number of named planes.");

        var expected = fields.ToDictionary(field => field.Name, StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        _planes = new Plane[planes.Count];
        for (int index = 0; index < planes.Count; index++)
        {
            var description = planes[index];
            if (description is null || !WorldArchiveCatalogues.IsStableId(description.Name) || !names.Add(description.Name) ||
                description.Width is < 1 or > 4096 || description.Height is < 1 or > 4096 ||
                description.Encoding is not ("raw" or "delta"))
                throw new InvalidDataException("Archive contains an invalid or duplicated plane declaration.");
            int size = description.Type switch
            {
                "uint8" => 1,
                "uint16" => 2,
                "uint32" or "int32" => 4,
                _ => throw new InvalidDataException($"Archive plane '{description.Name}' has an unsupported element type."),
            };
            int offset = -1;
            if (expected.Remove(description.Name, out var field))
            {
                if (description.Type != field.Type || description.Width != dims.Width || description.Height != dims.Height)
                    throw new InvalidDataException($"Archive plane '{description.Name}' has the wrong type or terrain resolution.");
                offset = field.Offset;
            }
            else if (description.Required)
            {
                throw new InvalidDataException($"Archive has an unknown required plane '{description.Name}'.");
            }
            _planes[index] = new(description, size, offset);
        }
        if (expected.Count != 0)
            throw new InvalidDataException($"Archive is missing the plane '{expected.Keys.First()}'.");
    }

    internal int ByteCount(WorldArchiveChunkInfo chunk)
    {
        int total = 0;
        foreach (var plane in _planes) total = checked(total + ByteCount(plane, chunk));
        return total;
    }

    private int ByteCount(Plane plane, WorldArchiveChunkInfo chunk)
    {
        var description = plane.Description;
        int width = Boundary(chunk.TileX + chunk.Width, description.Width, _mapWidth) - Boundary(chunk.TileX, description.Width, _mapWidth);
        int height = Boundary(chunk.TileY + chunk.Height, description.Height, _mapHeight) - Boundary(chunk.TileY, description.Height, _mapHeight);
        return checked(width * height * plane.BytesPerSample);
    }

    private static int Boundary(int tile, int planeSize, int mapSize) => (int)((long)tile * planeSize / mapSize);

    internal byte[] Encode(byte[] canonical, WorldArchiveChunkInfo chunk)
    {
        var encoded = new byte[ByteCount(chunk)];
        int nextPlane = 0;
        int sampleCount = chunk.Width * chunk.Height;
        foreach (var plane in _planes)
        {
            if (plane.CanonicalOffset < 0) throw new InvalidOperationException("Only known planes can be written from canonical tiles.");
            for (int index = 0; index < sampleCount; index++)
            {
                uint value = ReadValue(canonical, index, plane);
                if (plane.Description.Encoding == "delta")
                {
                    int neighbor = PredictorIndex(index, chunk.Width);
                    uint predicted = neighbor >= 0 ? ReadValue(canonical, neighbor, plane) : 0;
                    value = EncodeDifference(unchecked(value - predicted), plane.BytesPerSample);
                }
                for (int lane = 0; lane < plane.BytesPerSample; lane++)
                    encoded[nextPlane + lane * sampleCount + index] = (byte)(value >> (lane * 8));
            }
            nextPlane += ByteCount(plane, chunk);
        }
        return encoded;
    }

    internal byte[] Decode(byte[] encoded, WorldArchiveChunkInfo chunk)
    {
        int sampleCount = chunk.Width * chunk.Height;
        var canonical = new byte[sampleCount * _canonicalSize];
        int nextPlane = 0;
        foreach (var plane in _planes)
        {
            if (plane.CanonicalOffset >= 0)
            {
                for (int index = 0; index < sampleCount; index++)
                {
                    uint value = 0;
                    for (int lane = 0; lane < plane.BytesPerSample; lane++)
                        value |= (uint)encoded[nextPlane + lane * sampleCount + index] << (lane * 8);
                    if (plane.Description.Encoding == "delta")
                    {
                        int neighbor = PredictorIndex(index, chunk.Width);
                        uint predicted = neighbor >= 0 ? ReadValue(canonical, neighbor, plane) : 0;
                        value = unchecked(predicted + DecodeDifference(value, plane.BytesPerSample));
                    }
                    WriteValue(canonical, index, plane, value);
                }
            }
            nextPlane += ByteCount(plane, chunk);
        }
        return canonical;
    }

    // Predict with the left sample. The first value of each row uses the sample above, or zero at the origin.
    private static int PredictorIndex(int index, int width) => index % width == 0 ? index - width : index - 1;

    private uint ReadValue(byte[] canonical, int index, Plane plane)
    {
        int offset = index * _canonicalSize + plane.CanonicalOffset;
        return plane.BytesPerSample switch
        {
            1 => canonical[offset],
            2 => BinaryPrimitives.ReadUInt16LittleEndian(canonical.AsSpan(offset)),
            _ => BinaryPrimitives.ReadUInt32LittleEndian(canonical.AsSpan(offset)),
        };
    }

    private void WriteValue(byte[] canonical, int index, Plane plane, uint value)
    {
        int offset = index * _canonicalSize + plane.CanonicalOffset;
        switch (plane.BytesPerSample)
        {
            case 1: canonical[offset] = (byte)value; break;
            case 2: BinaryPrimitives.WriteUInt16LittleEndian(canonical.AsSpan(offset), (ushort)value); break;
            default: BinaryPrimitives.WriteUInt32LittleEndian(canonical.AsSpan(offset), value); break;
        }
    }

    private static uint EncodeDifference(uint value, int bytes) => bytes switch
    {
        1 => (byte)value,
        2 => ZigZag((short)value),
        _ => ZigZag(unchecked((int)value)),
    };

    private static uint ZigZag(int delta) => unchecked((uint)((delta << 1) ^ (delta >> 31)));

    private static uint DecodeDifference(uint value, int bytes) =>
        bytes == 1 ? value : unchecked((uint)((int)(value >> 1) ^ -(int)(value & 1)));
}
