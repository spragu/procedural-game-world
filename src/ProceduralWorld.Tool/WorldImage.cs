namespace ProceduralWorld.Tool;

internal static class WorldImage
{
    internal static void WriteBitmap(string path, int width, int height, byte[] rgba)
    {
        using var writer = new BinaryWriter(File.Create(path));
        int rowSize = (width * 3 + 3) & ~3;
        writer.Write((ushort)0x4D42);
        writer.Write(54 + rowSize * height);
        writer.Write(0);
        writer.Write(54);
        writer.Write(40);
        writer.Write(width);
        writer.Write(-height);
        writer.Write((ushort)1);
        writer.Write((ushort)24);
        writer.Write(0);
        writer.Write(rowSize * height);
        for (int field = 0; field < 4; field++) writer.Write(0);
        var row = new byte[rowSize];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int index = (y * width + x) * 4;
                row[x * 3] = rgba[index + 2];
                row[x * 3 + 1] = rgba[index + 1];
                row[x * 3 + 2] = rgba[index];
            }
            writer.Write(row);
        }
    }
}
