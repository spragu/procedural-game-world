namespace ProceduralWorld.Core.World.Gameplay;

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
        bool terrainAware = traversal.Profile.TerrainAwareRoads;
        float elevationScale = terrain.Options.Terraces?.ElevationScale ?? 40f;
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
            if (terrainAware)
            {
                float stepDistance = tileSize * (movement == 14 ? MathF.Sqrt(2f) : 1f);
                float grade = Math.Abs(tile.Elevation - terrain[from.X, from.Y].Elevation) * elevationScale / stepDistance;
                cost += (int)Math.Min(160f, grade * 64f) + GroundCost(tile.Biome);
            }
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
            if (terrainAware && path.Count > 2)
            {
                path = Smooth(path);
                length = 0f;
                slowTerrainCost = 0f;
                for (int i = 1; i < path.Count; i++)
                {
                    var from = path[i - 1];
                    var to = path[i];
                    float step = from.X == to.X || from.Y == to.Y ? 1f : MathF.Sqrt(2f);
                    length += step;
                    float multiplier = traversal.Rules.Multiplier(terrain[to.X, to.Y].Biome);
                    if (multiplier is > 0f and < 1f) slowTerrainCost += step * (1f / multiplier - 1f);
                }
            }
            length *= traversal.Scale.TileSize;
            float travelDistance = length + slowTerrainCost * traversal.Scale.TileSize;
            return new WorldRoute("Route", path.AsReadOnly(), length, travelDistance / traversal.Profile.MovementSpeed);
        }

        List<TilePosition> Smooth(List<TilePosition> path)
        {
            const int lookahead = 24;
            var smooth = new List<TilePosition>(path.Count) { path[0] };
            var line = new List<TilePosition>(lookahead);
            int[] windowCosts = new int[lookahead + 1];
            for (int anchor = 0; anchor < path.Count - 1;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int limit = Math.Min(path.Count - 1, anchor + lookahead);
                windowCosts[0] = 0;
                for (int end = anchor + 1; end <= limit; end++)
                {
                    // Keep a previously approved consecutive bank-to-bank crossing in its original shape.
                    if (terrain[path[end].X, path[end].Y].Biome == BiomeId.River ||
                        terrain[path[end - 1].X, path[end - 1].Y].Biome == BiomeId.River)
                    {
                        limit = end - 1;
                        break;
                    }
                    var from = path[end - 1];
                    var to = path[end];
                    var step = new TilePosition(to.X - from.X, to.Y - from.Y);
                    int movement = step.X != 0 && step.Y != 0 ? 14 : 10;
                    TryStep(from, step, movement, out _, out _, out int cost);
                    windowCosts[end - anchor] = windowCosts[end - anchor - 1] + cost;
                }

                int target = limit;
                while (target > anchor + 1)
                {
                    int originalCost = windowCosts[target - anchor];
                    if (TryLine(path[anchor], path[target], originalCost + originalCost / 50, line)) break;
                    target--;
                }
                if (target > anchor + 1)
                {
                    smooth.AddRange(line);
                    anchor = target;
                }
                else
                {
                    smooth.Add(path[++anchor]);
                }
            }
            return smooth;
        }

        bool TryLine(TilePosition from, TilePosition to, int budget, List<TilePosition> line)
        {
            line.Clear();
            int dx = Math.Abs(to.X - from.X), dy = -Math.Abs(to.Y - from.Y);
            int stepX = Math.Sign(to.X - from.X), stepY = Math.Sign(to.Y - from.Y);
            int error = dx + dy;
            while (from != to)
            {
                int twice = 2 * error;
                int x = 0, y = 0;
                if (twice >= dy) { error += dy; x = stepX; }
                if (twice <= dx) { error += dx; y = stepY; }
                if (!TryStep(from, new TilePosition(x, y), x == 0 || y == 0 ? 10 : 14,
                        out var next, out int index, out int cost) ||
                    terrain.Tiles[index].Biome == BiomeId.River || (budget -= cost) < 0)
                    return false;
                line.Add(next);
                from = next;
            }
            return true;
        }
    }

    private static int GroundCost(BiomeId biome) => biome switch
    {
        BiomeId.Marsh or BiomeId.SaltMarsh or BiomeId.Glacier => 28,
        BiomeId.ShallowWater or BiomeId.CoralReef or BiomeId.Stream => 18,
        BiomeId.RockyMountain or BiomeId.SnowPeak or BiomeId.Volcanic => 12,
        BiomeId.Rainforest or BiomeId.BorealForest or BiomeId.TemperateForest or BiomeId.Badlands => 6,
        _ => 0,
    };
}
