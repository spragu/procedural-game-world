namespace ProceduralWorld.Core.World.Hydrology;

internal sealed class DrainageMap
{
    private DrainageMap(int[] receivers, float[] spillElevation, int[] order, int[] catchmentArea)
    {
        Receivers = receivers;
        SpillElevation = spillElevation;
        Order = order;
        CatchmentArea = catchmentArea;
    }

    public int[] Receivers { get; }
    public float[] SpillElevation { get; }
    public int[] Order { get; }
    public int[] CatchmentArea { get; }

    public static DrainageMap Build(int width, int height, float[] elevation,
        CancellationToken cancellationToken = default) => Build(width, height, elevation, null, 0f, cancellationToken);

    public static DrainageMap Build(int width, int height, float[] elevation,
        bool[]? ocean, float seaLevel, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(elevation);
        if (elevation.Length != checked(width * height))
            throw new ArgumentException("Elevation dimensions must match the drainage grid.", nameof(elevation));
        if (ocean is not null && ocean.Length != elevation.Length)
            throw new ArgumentException("Ocean dimensions must match the drainage grid.", nameof(ocean));
        if (!float.IsFinite(seaLevel)) throw new ArgumentOutOfRangeException(nameof(seaLevel));
        cancellationToken.ThrowIfCancellationRequested();

        int count = elevation.Length;
        var receivers = new int[count];
        Array.Fill(receivers, -2);
        var spill = (float[])elevation.Clone();
        var order = new int[count];
        var area = new int[count];
        var frontier = new PriorityQueue<int, (float Height, int Index)>();
        var depression = new Queue<int>();
        int processed = 0;

        if (ocean is not null)
        {
            for (int row = 0; row < height; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int column = 0; column < width; column++)
                {
                    int index = row * width + column;
                    if (!ocean[index]) continue;
                    if (!float.IsFinite(elevation[index]))
                        throw new ArgumentException("Elevation must be finite.", nameof(elevation));
                    receivers[index] = -1;
                    spill[index] = seaLevel;
                    order[processed++] = index;
                    bool shoreline = false;
                    for (int nextY = Math.Max(0, row - 1); nextY <= Math.Min(height - 1, row + 1) && !shoreline; nextY++)
                        for (int nextX = Math.Max(0, column - 1); nextX <= Math.Min(width - 1, column + 1); nextX++)
                            if (!ocean[nextY * width + nextX]) { shoreline = true; break; }
                    if (shoreline) frontier.Enqueue(index, (seaLevel, index));
                }
            }
        }

        for (int row = 0; row < height; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddOutlet(row * width);
            if (width > 1) AddOutlet(row * width + width - 1);
        }
        for (int column = 1; column < width - 1; column++)
        {
            AddOutlet(column);
            if (height > 1) AddOutlet((height - 1) * width + column);
        }

        int iterations = 0;
        while (depression.Count > 0 || frontier.Count > 0)
        {
            if ((iterations++ & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            int current = depression.Count > 0 ? depression.Dequeue() : frontier.Dequeue();
            if (ocean is null || !ocean[current]) order[processed++] = current;
            int currentY = current / width;
            int currentX = current - currentY * width;

            for (int deltaY = -1; deltaY <= 1; deltaY++)
            {
                int nextY = currentY + deltaY;
                if ((uint)nextY >= (uint)height) continue;
                for (int deltaX = -1; deltaX <= 1; deltaX++)
                {
                    int nextX = currentX + deltaX;
                    if ((uint)nextX >= (uint)width) continue;
                    int next = nextY * width + nextX;
                    if (receivers[next] != -2) continue;
                    if (!float.IsFinite(elevation[next]))
                        throw new ArgumentException("Elevation must be finite.", nameof(elevation));
                    receivers[next] = current;
                    if (elevation[next] <= spill[current])
                    {
                        spill[next] = spill[current];
                        depression.Enqueue(next);
                    }
                    else frontier.Enqueue(next, (spill[next], next));
                }
            }
        }

        for (int position = count - 1; position >= 0; position--)
        {
            if ((position & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            int current = order[position];
            area[current]++;
            if (receivers[current] < 0) continue;
            int currentY = current / width;
            int currentX = current - currentY * width;
            float steepest = 0f;
            for (int deltaY = -1; deltaY <= 1; deltaY++)
            {
                int nextY = currentY + deltaY;
                if ((uint)nextY >= (uint)height) continue;
                for (int deltaX = -1; deltaX <= 1; deltaX++)
                {
                    int nextX = currentX + deltaX;
                    if ((uint)nextX >= (uint)width || (deltaX == 0 && deltaY == 0)) continue;
                    int next = nextY * width + nextX;
                    float slope = (spill[current] - spill[next]) *
                        (deltaX != 0 && deltaY != 0 ? 0.70710678f : 1f);
                    if (slope <= steepest) continue;
                    steepest = slope;
                    receivers[current] = next;
                }
            }
            area[receivers[current]] += area[current];
        }

        return new DrainageMap(receivers, spill, order, area);

        void AddOutlet(int index)
        {
            if (receivers[index] != -2) return;
            if (!float.IsFinite(elevation[index]))
                throw new ArgumentException("Elevation must be finite.", nameof(elevation));
            receivers[index] = -1;
            frontier.Enqueue(index, (spill[index], index));
        }
    }
}