namespace ProceduralWorld.Core.World.Gameplay;

/// <summary>Finds a coarse corridor for fine, clearance-checked regional road searches.</summary>
internal sealed class RoadSearchGrid(TraversalMap traversal, float radius)
{
    private const int Stride = 6;
    private readonly int _width = (traversal.Terrain.Width + Stride - 1) / Stride;
    private readonly int _height = (traversal.Terrain.Height + Stride - 1) / Stride;
    private static readonly TilePosition[] Directions =
        [new(-1, 0), new(1, 0), new(0, -1), new(0, 1), new(-1, -1), new(1, -1), new(-1, 1), new(1, 1)];

    public WorldRoute? Find(TilePosition start, TilePosition end, RouteSearchWorkspace workspace,
        Func<TilePosition, bool>? allowed, IReadOnlySet<int>? excluded, CancellationToken token)
    {
        if (FindCorridor(start, end, allowed, token) is { } corridor &&
            RoutePlanner.FindConstrained(traversal, start, end, radius, workspace,
                tile => corridor[Cell(tile)] && (allowed?.Invoke(tile) ?? true),
                excluded, CrossingPlanner.MaximumRiverSpan, token) is { } refined)
            return refined;

        return allowed is null
            ? RoutePlanner.FindWithWorkspace(traversal, start, end, radius, workspace, excluded, CrossingPlanner.MaximumRiverSpan, token)
            : RoutePlanner.FindConstrained(traversal, start, end, radius, workspace, allowed, excluded, CrossingPlanner.MaximumRiverSpan, token);
    }

    private bool[]? FindCorridor(TilePosition start, TilePosition end, Func<TilePosition, bool>? allowed, CancellationToken token)
    {
        int first = Cell(start), last = Cell(end);
        if (first == last) return null;
        var costs = new int[_width * _height];
        Array.Fill(costs, int.MaxValue);
        var parents = new int[costs.Length];
        var representatives = new TilePosition?[costs.Length];
        var sampled = new bool[costs.Length];
        var frontier = new PriorityQueue<(int Cell, int Cost), (int Estimate, int Cell)>();
        costs[first] = 0;
        representatives[first] = start;
        representatives[last] = end;
        sampled[first] = sampled[last] = true;
        frontier.Enqueue((first, 0), (0, first));
        int steps = 0;
        while (frontier.TryDequeue(out var current, out _))
        {
            if ((steps++ & 255) == 0) token.ThrowIfCancellationRequested();
            if (current.Cost != costs[current.Cell]) continue;
            if (current.Cell == last)
            {
                var mask = new bool[costs.Length];
                for (int cell = last;; cell = parents[cell])
                {
                    mask[cell] = true;
                    foreach (var direction in Directions)
                    {
                        int adjacent = Neighbor(cell, direction);
                        if (adjacent >= 0) mask[adjacent] = true;
                    }
                    if (cell == first) return mask;
                }
            }
            var from = representatives[current.Cell]!.Value;
            foreach (var direction in Directions)
            {
                int next = Neighbor(current.Cell, direction);
                if (next < 0 || Representative(next) is not { } to) continue;
                var middle = new TilePosition((from.X + to.X) / 2, (from.Y + to.Y) / 2);
                if (allowed?.Invoke(middle) == false || !traversal.CanOccupy(middle.X, middle.Y, radius)) continue;
                var land = traversal.Terrain[to.X, to.Y];
                var between = traversal.Terrain[middle.X, middle.Y];
                int cost = current.Cost + Metric(from, to) + (int)((land.Danger + between.Danger) * (8 * Stride)) +
                    (between.Biome == BiomeId.River ? 80 : 0);
                if (cost >= costs[next]) continue;
                costs[next] = cost;
                parents[next] = current.Cell;
                frontier.Enqueue((next, cost), (cost + Metric(to, end), next));
            }
        }
        return null;

        TilePosition? Representative(int cell)
        {
            if (sampled[cell]) return representatives[cell];
            sampled[cell] = true;
            int left = cell % _width * Stride, top = cell / _width * Stride;
            int right = Math.Min(left + Stride - 1, traversal.Terrain.Width - 1);
            int bottom = Math.Min(top + Stride - 1, traversal.Terrain.Height - 1);
            var center = new TilePosition((left + right) / 2, (top + bottom) / 2);
            if (Accepts(center)) return representatives[cell] = center;
            for (int y = top; y <= bottom; y += 2)
                for (int x = left; x <= right; x += 2)
                {
                    var candidate = new TilePosition(x, y);
                    if (Accepts(candidate)) return representatives[cell] = candidate;
                }
            return null;
        }

        bool Accepts(TilePosition tile) => traversal.CanOccupy(tile.X, tile.Y, radius) && (allowed?.Invoke(tile) ?? true);
    }

    private int Cell(TilePosition position) => position.X / Stride + position.Y / Stride * _width;

    private int Neighbor(int cell, TilePosition direction)
    {
        int x = cell % _width + direction.X, y = cell / _width + direction.Y;
        return (uint)x < (uint)_width && (uint)y < (uint)_height ? x + y * _width : -1;
    }

    private static int Metric(TilePosition from, TilePosition to)
    {
        int dx = Math.Abs(from.X - to.X), dy = Math.Abs(from.Y - to.Y);
        return Math.Max(dx, dy) * 10 + Math.Min(dx, dy) * 4;
    }
}
