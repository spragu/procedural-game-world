using System.Buffers.Binary;

namespace ProceduralWorld.Core.Archive;

/// <summary>Row-major connected parcel IDs encoded as pairs of little-endian ID and run length.</summary>
public sealed record WorldParcelPlan(int TargetArea, int MinimumArea, int PlotCount, byte[] Runs)
{
    public const int MaximumPlots = 2048;

    internal static WorldParcelPlan Encode(int[] tiles, int target, int minimum, int count)
    {
        using var stream = new MemoryStream();
        Span<byte> run = stackalloc byte[4];
        for (int start = 0; start < tiles.Length;)
        {
            int end = start + 1;
            while (end < tiles.Length && end - start < ushort.MaxValue && tiles[end] == tiles[start]) end++;
            BinaryPrimitives.WriteUInt16LittleEndian(run, checked((ushort)tiles[start]));
            BinaryPrimitives.WriteUInt16LittleEndian(run[2..], (ushort)(end - start));
            stream.Write(run);
            start = end;
        }
        return new(target, minimum, count, stream.ToArray());
    }

    public int[] Decode(int width, int height, CancellationToken cancellationToken = default)
    {
        int tileCount = checked(width * height);
        if (width is < 8 or > 2048 || height is < 8 or > 2048 ||
            TargetArea is < 64 or > 16384 || MinimumArea < 64 || MinimumArea > TargetArea ||
            PlotCount is < 1 or > MaximumPlots || Runs is null || Runs.Length % 4 != 0 ||
            Runs.Length > (long)tileCount * 4)
            throw new InvalidDataException("Archive parcel settings or runs are invalid.");
        var tiles = new int[tileCount];
        var areas = new int[PlotCount];
        int next = 0;
        for (int offset = 0; offset < Runs.Length; offset += 4)
        {
            int id = BinaryPrimitives.ReadUInt16LittleEndian(Runs.AsSpan(offset, 2));
            int length = BinaryPrimitives.ReadUInt16LittleEndian(Runs.AsSpan(offset + 2, 2));
            if (id >= PlotCount || length == 0 || length > tiles.Length - next)
                throw new InvalidDataException("An archive parcel run exceeds its tile or parcel bounds.");
            Array.Fill(tiles, id, next, length);
            areas[id] += length;
            next += length;
        }
        if (next != tiles.Length || areas.Any(area => area < MinimumArea))
            throw new InvalidDataException("Archive parcels must cover the map and meet their minimum area.");
        var checkedPlots = new bool[PlotCount];
        var visited = new bool[tileCount];
        var frontier = new int[tileCount];
        for (int tile = 0; tile < tiles.Length; tile++)
        {
            if (visited[tile]) continue;
            cancellationToken.ThrowIfCancellationRequested();
            int id = tiles[tile];
            if (checkedPlots[id]) throw new InvalidDataException("An archive parcel has disconnected tiles.");
            checkedPlots[id] = true;
            int tail = 0;
            Enqueue(tile);
            for (int head = 0; head < tail; head++)
                for (int direction = 0; direction < 4; direction++)
                    Enqueue(Neighbor(frontier[head], direction, width, height));

            void Enqueue(int neighbor)
            {
                if (neighbor < 0 || visited[neighbor] || tiles[neighbor] != id) return;
                visited[neighbor] = true;
                frontier[tail++] = neighbor;
            }
        }
        return tiles;
    }

    internal static int Neighbor(int tile, int direction, int width, int height) => direction switch
    {
        0 => tile % width > 0 ? tile - 1 : -1,
        1 => tile % width + 1 < width ? tile + 1 : -1,
        2 => tile >= width ? tile - width : -1,
        _ => tile < width * (height - 1) ? tile + width : -1,
    };
}
