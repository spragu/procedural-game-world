namespace ProceduralWorld.Core.World.Gameplay;

public sealed record WorldRoute(string Name, IReadOnlyList<TilePosition> Tiles, float Length, float TravelSeconds);

internal sealed class RouteSearchWorkspace
{
    public RouteSearchWorkspace(int tileCount)
    {
        Costs = new int[tileCount];
        Parents = new byte[tileCount];
    }

    public int[] Costs { get; }
    public byte[] Parents { get; }
    public PriorityQueue<(int Index, int Cost), (int Estimate, int Index)> Frontier { get; } = new();

    public void Reset(int tileCount)
    {
        if (tileCount != Costs.Length) throw new ArgumentException("Search workspace dimensions do not match the terrain.", nameof(tileCount));
        Array.Fill(Costs, int.MaxValue);
        Frontier.Clear();
    }
}

public static class RoutePlanner
{
    private static readonly TilePosition[] Directions =
        [new(-1, 0), new(1, 0), new(0, -1), new(0, 1), new(-1, -1), new(1, -1), new(-1, 1), new(1, 1)];

    public static WorldRoute? Find(
        TraversalMap traversal,
        TilePosition start,
        TilePosition destination,
        float radius,
        IReadOnlySet<int>? excluded = null,
        CancellationToken cancellationToken = default)
        => FindWithWorkspace(traversal, start, destination, radius, null, excluded, cancellationToken);

    internal static WorldRoute? FindWithWorkspace(
        TraversalMap traversal,
        TilePosition start,
        TilePosition destination,
        float radius,
        RouteSearchWorkspace? workspace,
        IReadOnlySet<int>? excluded = null,
        CancellationToken cancellationToken = default)
        => Search(traversal, start, destination, radius, workspace, excluded, null, cancellationToken);

    internal static WorldRoute? FindConstrained(
        TraversalMap traversal,
        TilePosition start,
        TilePosition destination,
        float radius,
        RouteSearchWorkspace workspace,
        Func<TilePosition, bool> allowed,
        IReadOnlySet<int>? excluded = null,
        CancellationToken cancellationToken = default)
        => Search(traversal, start, destination, radius, workspace, excluded, allowed, cancellationToken);

    private static WorldRoute? Search(
        TraversalMap traversal,
        TilePosition start,
        TilePosition destination,
        float radius,
        RouteSearchWorkspace? workspace,
        IReadOnlySet<int>? excluded,
        Func<TilePosition, bool>? allowed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(traversal);
        cancellationToken.ThrowIfCancellationRequested();
        if (!traversal.CanOccupy(start.X, start.Y, radius) || !traversal.CanOccupy(destination.X, destination.Y, radius)) return null;
        if (allowed is not null && (!allowed(start) || !allowed(destination))) return null;
        var terrain = traversal.Terrain;
        int width = terrain.Width;
        int startIndex = terrain.Index(start.X, start.Y);
        int destinationIndex = terrain.Index(destination.X, destination.Y);
        workspace ??= new RouteSearchWorkspace(terrain.TileCount);
        workspace.Reset(terrain.TileCount);
        var costs = workspace.Costs;
        var parents = workspace.Parents;
        var frontier = workspace.Frontier;
        costs[startIndex] = 0;
        frontier.Enqueue((startIndex, 0), (Estimate(start), startIndex));
        int visited = 0;

        while (frontier.TryDequeue(out var current, out _))
        {
            if ((visited++ & 511) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (current.Cost != costs[current.Index]) continue;
            if (current.Index == destinationIndex) return Trace();
            var position = new TilePosition(current.Index % width, current.Index / width);
            for (int directionIndex = 0; directionIndex < Directions.Length; directionIndex++)
            {
                var direction = Directions[directionIndex];
                var next = new TilePosition(position.X + direction.X, position.Y + direction.Y);
                if (allowed is not null && (!allowed(next) ||
                    (direction.X != 0 && direction.Y != 0 &&
                        (!allowed(new(position.X, next.Y)) || !allowed(new(next.X, position.Y)))))) continue;
                if (!traversal.CanStep(position, next, radius)) continue;
                int nextIndex = next.Y * width + next.X;
                if (excluded?.Contains(nextIndex) == true && nextIndex != destinationIndex) continue;
                int movement = direction.X == 0 || direction.Y == 0 ? 10 : 14;
                int constructionCost = terrain.Tiles[nextIndex].Biome == BiomeId.River ? 80 : 0;
                int candidateCost = current.Cost + movement + constructionCost + (int)(terrain.Tiles[nextIndex].Danger * 16f);
                if (candidateCost >= costs[nextIndex]) continue;
                costs[nextIndex] = candidateCost;
                parents[nextIndex] = (byte)(directionIndex + 1);
                frontier.Enqueue((nextIndex, candidateCost), (candidateCost + Estimate(next), nextIndex));
            }
        }

        return null;

        int Estimate(TilePosition position)
        {
            int deltaX = Math.Abs(destination.X - position.X);
            int deltaY = Math.Abs(destination.Y - position.Y);
            return 10 * Math.Max(deltaX, deltaY) + 4 * Math.Min(deltaX, deltaY);
        }

        WorldRoute Trace()
        {
            var path = new List<TilePosition>();
            int current = destinationIndex;
            float length = 0f;
            while (current != startIndex)
            {
                if ((path.Count & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
                path.Add(new(current % width, current / width));
                var direction = Directions[parents[current] - 1];
                length += direction.X == 0 || direction.Y == 0 ? 1f : MathF.Sqrt(2f);
                current -= direction.Y * width + direction.X;
            }
            path.Add(start);
            path.Reverse();
            length *= traversal.Scale.TileSize;
            return new WorldRoute("Route", path.AsReadOnly(), length, length / traversal.Profile.MovementSpeed);
        }
    }
}