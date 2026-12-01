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
    private ushort[]? _riverEdgeLengths;

    public ushort[] RiverEdgeLengths => _riverEdgeLengths ??= new ushort[Costs.Length];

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
        => FindWithWorkspace(traversal, start, destination, radius, null, excluded, cancellationToken: cancellationToken);

    internal static WorldRoute? FindWithWorkspace(
        TraversalMap traversal,
        TilePosition start,
        TilePosition destination,
        float radius,
        RouteSearchWorkspace? workspace,
        IReadOnlySet<int>? excluded = null,
        float? maximumRiverSpan = null,
        CancellationToken cancellationToken = default)
        => Search(traversal, start, destination, radius, workspace, excluded, null, maximumRiverSpan, cancellationToken);

    internal static WorldRoute? FindConstrained(
        TraversalMap traversal,
        TilePosition start,
        TilePosition destination,
        float radius,
        RouteSearchWorkspace workspace,
        Func<TilePosition, bool> allowed,
        IReadOnlySet<int>? excluded = null,
        float? maximumRiverSpan = null,
        CancellationToken cancellationToken = default)
        => Search(traversal, start, destination, radius, workspace, excluded, allowed, maximumRiverSpan, cancellationToken);

    private static WorldRoute? Search(
        TraversalMap traversal,
        TilePosition start,
        TilePosition destination,
        float radius,
        RouteSearchWorkspace? workspace,
        IReadOnlySet<int>? excluded,
        Func<TilePosition, bool>? allowed,
        float? maximumRiverSpan,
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
        if (maximumRiverSpan.HasValue &&
            (terrain.Tiles[startIndex].Biome == BiomeId.River || terrain.Tiles[destinationIndex].Biome == BiomeId.River))
            return null;

        workspace ??= new RouteSearchWorkspace(terrain.TileCount);
        workspace.Reset(terrain.TileCount);
        var costs = workspace.Costs;
        var parents = workspace.Parents;
        var frontier = workspace.Frontier;
        ushort[]? edgeLengths = maximumRiverSpan.HasValue ? workspace.RiverEdgeLengths : null;
        float riverSpan = maximumRiverSpan.GetValueOrDefault();
        float tileSize = traversal.Scale.TileSize;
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
                bool diagonal = direction.X != 0 && direction.Y != 0;
                int movement = diagonal ? 14 : 10;
                if (!TryStep(position, direction, movement, out var next, out int nextIndex, out int edgeCost)) continue;

                int steps = 1;
                if (edgeLengths is not null && terrain.Tiles[nextIndex].Biome == BiomeId.River)
                {
                    // Treat a bridge as one bank-to-bank edge. River cells never become search nodes,
                    // so a route cannot turn and spend several short crossings on one long run.
                    float stepLength = diagonal ? tileSize * MathF.Sqrt(2f) : tileSize;
                    while (terrain.Tiles[nextIndex].Biome == BiomeId.River)
                    {
                        if (steps * stepLength > riverSpan ||
                            !TryStep(next, direction, movement, out next, out nextIndex, out int stepCost))
                        {
                            nextIndex = -1;
                            break;
                        }
                        edgeCost += stepCost;
                        steps++;
                    }
                    if (nextIndex < 0) continue;
                }

                int candidateCost = current.Cost + edgeCost;
                if (candidateCost >= costs[nextIndex]) continue;
                costs[nextIndex] = candidateCost;
                parents[nextIndex] = (byte)(directionIndex + 1);
                if (edgeLengths is not null) edgeLengths[nextIndex] = (ushort)steps;
                frontier.Enqueue((nextIndex, candidateCost), (candidateCost + Estimate(next), nextIndex));
            }
        }

        return null;

        bool TryStep(TilePosition from, TilePosition direction, int movement,
            out TilePosition next, out int nextIndex, out int cost)
        {
            next = new TilePosition(from.X + direction.X, from.Y + direction.Y);
            nextIndex = -1;
            cost = 0;
            if (!traversal.CanStep(from, next, radius)) return false;
            if (allowed is not null && (!allowed(next) ||
                (direction.X != 0 && direction.Y != 0 &&
                    (!allowed(new(from.X, next.Y)) || !allowed(new(next.X, from.Y)))))) return false;

            nextIndex = next.Y * width + next.X;
            if (excluded?.Contains(nextIndex) == true && nextIndex != destinationIndex) return false;
            WorldTile tile = terrain.Tiles[nextIndex];
            int constructionCost = tile.Biome == BiomeId.River ? 80 : 0;
            cost = movement + constructionCost + (int)(tile.Danger * 16f);
            return true;
        }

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
            float slowTerrainCost = 0f;
            while (current != startIndex)
            {
                if ((path.Count & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
                var direction = Directions[parents[current] - 1];
                int steps = edgeLengths?[current] ?? 1;
                float stepLength = direction.X == 0 || direction.Y == 0 ? 1f : MathF.Sqrt(2f);
                for (int step = 0; step < steps; step++)
                {
                    path.Add(new(current % width, current / width));
                    length += stepLength;
                    float multiplier = traversal.Rules.Multiplier(terrain.Tiles[current].Biome);
                    if (multiplier is > 0f and < 1f) slowTerrainCost += stepLength * (1f / multiplier - 1f);
                    current -= direction.Y * width + direction.X;
                }
            }
            path.Add(start);
            path.Reverse();
            length *= traversal.Scale.TileSize;
            float travelDistance = length + slowTerrainCost * traversal.Scale.TileSize;
            return new WorldRoute("Route", path.AsReadOnly(), length, travelDistance / traversal.Profile.MovementSpeed);
        }
    }
}
