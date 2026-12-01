namespace ProceduralWorld.Core.World.Gameplay;

public sealed record ConnectedArea(int Id, int TileCount, TilePosition Anchor);

public sealed class ConnectivityMap
{
    private readonly int[] _labels;
    private readonly int _width;
    private readonly int _height;

    internal ConnectivityMap(TraversalMap traversal, int[] labels, List<ConnectedArea> areas)
    {
        _width = traversal.Terrain.Width;
        _height = traversal.Terrain.Height;
        _labels = labels;
        Areas = areas.AsReadOnly();
        WalkableTiles = areas.Sum(area => area.TileCount);
    }

    public IReadOnlyList<ConnectedArea> Areas { get; }
    public int WalkableTiles { get; }
    public int AreaAt(int x, int y) => (uint)x < (uint)_width && (uint)y < (uint)_height ? _labels[y * _width + x] : 0;
    internal ReadOnlySpan<int> Labels => _labels;

    public static ConnectivityMap Build(TraversalMap traversal, float radius, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(traversal);
        if (!float.IsFinite(radius) || radius <= 0f) throw new ArgumentOutOfRangeException(nameof(radius));
        cancellationToken.ThrowIfCancellationRequested();
        var terrain = traversal.Terrain;
        var labels = new int[terrain.TileCount];
        var areas = new List<ConnectedArea>();
        var frontier = new Queue<int>();
        int width = terrain.Width;

        for (int index = 0; index < labels.Length; index++)
        {
            if (index % width == 0) cancellationToken.ThrowIfCancellationRequested();
            int column = index % width;
            int row = index / width;
            if (labels[index] != 0 || !traversal.CanOccupy(column, row, radius)) continue;
            int areaId = areas.Count + 1;
            int count = 0;
            labels[index] = areaId;
            frontier.Enqueue(index);
            while (frontier.TryDequeue(out int current))
            {
                if ((count++ & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                int currentX = current % width;
                int currentY = current / width;
                Visit(currentX - 1, currentY);
                Visit(currentX + 1, currentY);
                Visit(currentX, currentY - 1);
                Visit(currentX, currentY + 1);
            }
            areas.Add(new ConnectedArea(areaId, count, new(column, row)));

            void Visit(int nextX, int nextY)
            {
                if (!traversal.CanOccupy(nextX, nextY, radius)) return;
                int next = nextY * width + nextX;
                if (labels[next] != 0) return;
                labels[next] = areaId;
                frontier.Enqueue(next);
            }
        }

        return new ConnectivityMap(traversal, labels, areas);
    }
}
