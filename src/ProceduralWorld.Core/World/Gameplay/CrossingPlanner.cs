namespace ProceduralWorld.Core.World.Gameplay;

internal static class CrossingPlanner
{
    internal const float MaximumRiverSpan = 16f;

    internal static void AddFords(WorldMap terrain, IReadOnlyList<WorldRoute> routes, float width,
        List<WorldCrossing> crossings, GameplayReservation[] reservations, CancellationToken token)
    {
        var wetCells = new HashSet<TilePosition>();
        float tileSize = terrain.Scale.TileSize;
        foreach (var route in routes)
        {
            var path = route.Tiles;
            for (int i = 1; i < path.Count - 1; i++)
            {
                token.ThrowIfCancellationRequested();
                if (terrain[path[i].X, path[i].Y].Biome != BiomeId.Stream) continue;
                int first = i;
                while (i < path.Count && terrain[path[i].X, path[i].Y].Biome == BiomeId.Stream) i++;
                if (i == path.Count || Biomes.Get(terrain[path[i].X, path[i].Y].Biome).IsWater ||
                    Biomes.Get(terrain[path[first - 1].X, path[first - 1].Y].Biome).IsWater ||
                    SquaredDistance(path[first - 1], path[i]) * tileSize * tileSize > MaximumRiverSpan * MaximumRiverSpan)
                    continue;
                var center = path[(first + i - 1) / 2];
                if (wetCells.Contains(center)) continue;
                var ford = new WorldCrossing(crossings.Count + 1, path[first - 1], path[i], center, width) { IsFord = true };
                crossings.Add(ford);
                int edge = (int)MathF.Ceiling(width / (2f * tileSize));
                for (int step = first; step < i; step++)
                {
                    var point = path[step];
                    wetCells.Add(point);
                    for (int y = Math.Max(0, point.Y - edge); y <= Math.Min(terrain.Height - 1, point.Y + edge); y++)
                        for (int x = Math.Max(0, point.X - edge); x <= Math.Min(terrain.Width - 1, point.X + edge); x++)
                            if (terrain[x, y].Biome == BiomeId.Stream && ford.DistanceTo(new(x, y), tileSize) == 0)
                                reservations[terrain.Index(x, y)] |= GameplayReservation.Crossing | GameplayReservation.NoSpawn;
                }
            }
        }
    }

    private readonly record struct BridgeSite(TilePosition From, TilePosition To, TilePosition Center, bool Horizontal, int HalfWidth)
    {
        public int MinX => Horizontal ? From.X : Center.X - HalfWidth;
        public int MaxX => Horizontal ? To.X : Center.X + HalfWidth;
        public int MinY => Horizontal ? Center.Y - HalfWidth : From.Y;
        public int MaxY => Horizontal ? Center.Y + HalfWidth : To.Y;
        public int Span => Math.Abs(From.X - To.X) + Math.Abs(From.Y - To.Y);
        public WorldCrossing Describe(int id, float tileSize) => new(id, From, To, Center, (HalfWidth * 2 + 1) * tileSize);
    }

    public static List<WorldCrossing> Build(
        WorldMap terrain, WorldTile[] tiles, GameplayProfile profile, CancellationToken cancellationToken)
    {
        var scale = profile.GetScale(terrain);
        int spacing = Math.Max(8, (int)MathF.Ceiling(64f / scale.TileSize));
        float routeWidth = Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth);
        var crossings = new List<WorldCrossing>();
        ConnectAreas(3f * routeWidth);
        if (crossings.Count < 6) ConnectAreas(routeWidth);
        return crossings;

        void ConnectAreas(float width)
        {
            var traversal = TraversalPlanner.Build(terrain, profile, cancellationToken);
            var areas = ConnectivityMap.Build(traversal, width / 2f, cancellationToken);
            if (areas.Areas.Count < 2) return;

            var parents = Enumerable.Range(0, areas.Areas.Count + 1).ToArray();
            var candidates = FindSites(terrain, scale, width, cancellationToken)
                .Select(site => (Site: site, From: areas.AreaAt(site.From.X, site.From.Y), To: areas.AreaAt(site.To.X, site.To.Y)))
                .Where(candidate => candidate.From != 0 && candidate.To != 0 && candidate.From != candidate.To)
                .OrderByDescending(candidate => areas.Areas[candidate.From - 1].TileCount + areas.Areas[candidate.To - 1].TileCount)
                .ThenBy(candidate => candidate.Site.Span)
                .ThenBy(candidate => candidate.Site.Center.Y).ThenBy(candidate => candidate.Site.Center.X);

            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (crossings.Count == 6) break;
                int from = Root(candidate.From);
                int to = Root(candidate.To);
                if (from == to) continue;
                if (crossings.Any(crossing =>
                    SquaredDistance(candidate.Site.Center, crossing.Center) < (long)spacing * spacing)) continue;

                Paint(candidate.Site, terrain, tiles);
                parents[to] = from;
                crossings.Add(candidate.Site.Describe(crossings.Count + 1, scale.TileSize));
            }

            int Root(int area)
            {
                while (parents[area] != area)
                {
                    parents[area] = parents[parents[area]];
                    area = parents[area];
                }
                return area;
            }
        }
    }

    public static WorldRoute? TryRepair(
        TraversalMap traversal,
        WorldTile[] tiles,
        TilePosition start,
        TilePosition destination,
        IReadOnlySet<int> excluded,
        List<WorldCrossing> crossings,
        Func<WorldRoute, WorldCrossing, bool> acceptRoute,
        CancellationToken cancellationToken,
        RouteSearchWorkspace? workspace = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var terrain = traversal.Terrain;
        var profile = traversal.Profile;
        float radius = Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f;
        var reachable = new byte[terrain.TileCount];
        Flood(start, 1);
        if (reachable[terrain.Index(destination.X, destination.Y)] == 1) return null;
        Flood(destination, 2);

        var candidates = FindSites(terrain, traversal.Scale, radius * 2f, cancellationToken)
            .Where(site => JoinsSides(site.From, site.To))
            .OrderBy(site => site.Span).ThenBy(site => site.Center.Y).ThenBy(site => site.Center.X)
            .Take(3).ToArray();
        foreach (var site in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var previous = new Dictionary<int, WorldTile>();
            for (int row = site.MinY; row <= site.MaxY; row++)
                for (int column = site.MinX; column <= site.MaxX; column++)
                {
                    int index = terrain.Index(column, row);
                    previous.Add(index, tiles[index]);
                }

            bool committed = false;
            try
            {
                Paint(site, terrain, tiles);
                var repaired = TraversalPlanner.Build(terrain, profile, cancellationToken);
                var route = RoutePlanner.FindWithWorkspace(repaired, start, destination, radius, workspace, excluded,
                    cancellationToken: cancellationToken);
                var crossing = site.Describe(crossings.Count + 1, traversal.Scale.TileSize) with { IsRouteRepair = true };
                if (route is null || !acceptRoute(route, crossing)) continue;
                cancellationToken.ThrowIfCancellationRequested();
                crossings.Add(crossing);
                committed = true;
                return route;
            }
            finally
            {
                if (!committed)
                    foreach (var (index, tile) in previous) tiles[index] = tile;
            }
        }
        return null;

        bool JoinsSides(TilePosition from, TilePosition to)
        {
            byte fromSide = reachable[terrain.Index(from.X, from.Y)];
            byte toSide = reachable[terrain.Index(to.X, to.Y)];
            return fromSide != 0 && toSide != 0 && fromSide != toSide;
        }

        void Flood(TilePosition seed, byte side)
        {
            if (!traversal.CanOccupy(seed.X, seed.Y, radius)) return;
            var frontier = new Queue<int>();
            int seedIndex = terrain.Index(seed.X, seed.Y);
            reachable[seedIndex] = side;
            frontier.Enqueue(seedIndex);
            int visited = 0;
            while (frontier.TryDequeue(out int current))
            {
                if ((visited++ & 511) == 0) cancellationToken.ThrowIfCancellationRequested();
                int column = current % terrain.Width;
                int row = current / terrain.Width;
                Visit(column - 1, row);
                Visit(column + 1, row);
                Visit(column, row - 1);
                Visit(column, row + 1);
            }

            void Visit(int column, int row)
            {
                if (!traversal.CanOccupy(column, row, radius)) return;
                int index = terrain.Index(column, row);
                if (reachable[index] != 0 || excluded.Contains(index)) return;
                reachable[index] = side;
                frontier.Enqueue(index);
            }
        }
    }

    private static void Paint(BridgeSite site, WorldMap terrain, WorldTile[] tiles)
    {
        for (int row = site.MinY; row <= site.MaxY; row++)
            for (int column = site.MinX; column <= site.MaxX; column++)
            {
                int index = terrain.Index(column, row);
                var tile = tiles[index];
                var biome = tile.Biome is BiomeId.River or BiomeId.RiverBridge ? BiomeId.RiverBridge : BiomeId.AncientRoad;
                tiles[index] = Surface(tile, biome);
            }
    }

    private static IEnumerable<BridgeSite> FindSites(WorldMap terrain, WorldScale scale, float width, CancellationToken cancellationToken)
    {
        int halfWidth = (int)MathF.Ceiling(width / (2f * scale.TileSize) + 0.5f);
        int maxSpan = (int)MathF.Min(Math.Max(terrain.Width, terrain.Height), MaximumRiverSpan / scale.TileSize);
        if (maxSpan < 1) yield break;
        int padding = halfWidth + 1;
        int sampleStep = Math.Max(1, (int)(width / (4f * scale.TileSize)));
        for (int row = padding; row < terrain.Height - padding; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool horizontalRow = (row - padding) % sampleStep == 0;
            for (int column = padding; column < terrain.Width - padding; column++)
            {
                bool verticalColumn = (column - padding) % sampleStep == 0;
                if (!horizontalRow && !verticalColumn) continue;
                if (terrain[column, row].Biome != BiomeId.River) continue;
                if (horizontalRow && terrain[column - 1, row].Biome != BiomeId.River &&
                    TryCandidate(column, row, horizontal: true) is { } horizontal) yield return horizontal;
                if (verticalColumn && terrain[column, row - 1].Biome != BiomeId.River &&
                    TryCandidate(column, row, horizontal: false) is { } vertical) yield return vertical;
            }
        }

        BridgeSite? TryCandidate(int column, int row, bool horizontal)
        {
            int deltaX = horizontal ? 1 : 0;
            int deltaY = horizontal ? 0 : 1;
            int before = Bank(-1);
            int after = Bank(1);
            if (before == 0 || after == 0 || before + after > maxSpan + 1) return null;
            int firstWater = 1 - before;
            int lastWater = after - 1;
            for (int lane = -halfWidth; lane <= halfWidth; lane++)
            {
                for (int along = -maxSpan; along <= maxSpan; along++)
                {
                    int sampleX = column + along * deltaX + lane * deltaY;
                    int sampleY = row + along * deltaY + lane * deltaX;
                    if (!terrain.TryGet(sampleX, sampleY, out var tile) || tile.Biome != BiomeId.River) continue;
                    firstWater = Math.Min(firstWater, along);
                    lastWater = Math.Max(lastWater, along);
                }
                if (lastWater - firstWater + 1 > maxSpan) return null;
            }
            before = 1 - firstWater;
            after = lastWater + 1;
            var from = new TilePosition(column - (before + padding) * deltaX, row - (before + padding) * deltaY);
            var to = new TilePosition(column + (after + padding) * deltaX, row + (after + padding) * deltaY);
            int minX = horizontal ? from.X : column - halfWidth;
            int maxX = horizontal ? to.X : column + halfWidth;
            int minY = horizontal ? row - halfWidth : from.Y;
            int maxY = horizontal ? row + halfWidth : to.Y;
            if (!terrain.InBounds(minX, minY) || !terrain.InBounds(maxX, maxY)) return null;
            for (int footprintY = minY; footprintY <= maxY; footprintY++)
            {
                for (int footprintX = minX; footprintX <= maxX; footprintX++)
                {
                    var biome = terrain[footprintX, footprintY].Biome;
                    if (biome != BiomeId.River && !Biomes.Get(biome).IsPassable) return null;
                    bool landing = horizontal
                        ? footprintX < column - before || footprintX > column + after
                        : footprintY < row - before || footprintY > row + after;
                    if (landing && biome == BiomeId.River) return null;
                }
            }
            return new BridgeSite(from, to, new(column, row), horizontal, halfWidth);

            int Bank(int sign)
            {
                for (int step = 1; step <= maxSpan; step++)
                {
                    if (!terrain.TryGet(column + sign * step * deltaX, row + sign * step * deltaY, out var tile)) return 0;
                    if (tile.Biome == BiomeId.River) continue;
                    return Biomes.Get(tile.Biome).IsPassable ? step : 0;
                }
                return 0;
            }
        }
    }

    internal static WorldTile Surface(WorldTile tile, BiomeId biome, float? elevation = null, float? danger = null, float? slope = null) =>
        new(biome, elevation ?? tile.Elevation, tile.Temperature, tile.Moisture, tile.ShoreDistance,
            tile.RiverFlow, slope ?? tile.Slope, danger ?? tile.Danger);

    internal static long SquaredDistance(TilePosition first, TilePosition second)
    {
        long deltaX = first.X - second.X;
        long deltaY = first.Y - second.Y;
        return deltaX * deltaX + deltaY * deltaY;
    }
}
