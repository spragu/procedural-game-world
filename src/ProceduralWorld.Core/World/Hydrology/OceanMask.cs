namespace ProceduralWorld.Core.World.Hydrology;

internal static class OceanMask
{
    public static bool[] Build(int width, int height, float[] elevation, float seaLevel,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ocean = new bool[elevation.Length];
        var frontier = new Queue<int>();
        for (int row = 0; row < height; row++)
        {
            Add(row * width);
            Add(row * width + width - 1);
        }
        for (int column = 1; column < width - 1; column++)
        {
            Add(column);
            Add((height - 1) * width + column);
        }
        int processed = 0;
        while (frontier.TryDequeue(out int current))
        {
            if ((processed++ & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            int row = current / width;
            int column = current - row * width;
            for (int deltaY = -1; deltaY <= 1; deltaY++)
            {
                int nextY = row + deltaY;
                if ((uint)nextY >= (uint)height) continue;
                for (int deltaX = -1; deltaX <= 1; deltaX++)
                {
                    int nextX = column + deltaX;
                    if ((uint)nextX < (uint)width) Add(nextY * width + nextX);
                }
            }
        }
        return ocean;

        void Add(int index)
        {
            if (ocean[index] || elevation[index] >= seaLevel) return;
            ocean[index] = true;
            frontier.Enqueue(index);
        }
    }
}