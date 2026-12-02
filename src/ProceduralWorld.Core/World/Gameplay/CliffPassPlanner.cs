namespace ProceduralWorld.Core.World.Gameplay;

internal static class CliffPassPlanner
{
    private static readonly (int X, int Y)[] Neighbors = [(-1, 0), (1, 0), (0, -1), (0, 1)];

    internal static void OpenPasses(WorldMap terrain, WorldTile[] tiles, GameplayProfile profile, CancellationToken cancellationToken,
        ReadOnlySpan<GameplayReservation> protectedTiles = default)
    {
        var openTerrain = TraversalPlanner.BuildWithoutCliffs(terrain, profile, cancellationToken);
        for (int index = 0; index < protectedTiles.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (protectedTiles[index] != GameplayReservation.None && openTerrain.Rules.CanWalk(tiles[index].Biome)
                && terrain.IsCliff(index % terrain.Width, index / terrain.Width))
                tiles[index] = CrossingPlanner.Surface(tiles[index], BiomeId.AncientRoad);
        }
        var terracedTerrain = TraversalPlanner.Build(terrain, profile, cancellationToken);
        float routeRadius = Math.Max(profile.ArenaExitWidth / 2f, profile.MinimumRouteWidth / 2f + profile.PlayerRadius);
        var radii = new[] { profile.PlayerRadius, routeRadius, 1f, .35f }
            .GroupBy(radius => (int)MathF.Ceiling(radius / terrain.Scale.TileSize + .5f))
            .OrderByDescending(group => group.Key);
        foreach (var group in radii)
        {
            float radius = group.Max();
            var baseline = ConnectivityMap.Build(openTerrain, radius, cancellationToken);
            var original = ConnectivityMap.Build(terracedTerrain, radius, cancellationToken);
            if (PreservesAreas(baseline, original, cancellationToken)) continue;

            var previous = new Dictionary<int, WorldTile>();
            bool accepted = false;
            try
            {
                var trial = terracedTerrain;
                var connected = original;
                do
                {
                    int oldCount = previous.Count;
                    Carve(baseline, connected, group.Key - 1, terrain, tiles, previous, cancellationToken);
                    if (previous.Count == oldCount)
                        throw new GameplayGenerationException($"Cliff passes failed to restore terrain connectivity at radius {radius}.");
                    trial = TraversalPlanner.Build(terrain, profile, cancellationToken);
                    connected = ConnectivityMap.Build(trial, radius, cancellationToken);
                } while (!PreservesAreas(baseline, connected, cancellationToken));
                terracedTerrain = trial;
                accepted = true;
            }
            finally
            {
                if (!accepted)
                    foreach (var (index, tile) in previous) tiles[index] = tile;
            }
        }
    }

    private static bool PreservesAreas(ConnectivityMap baseline, ConnectivityMap trial, CancellationToken cancellationToken)
    {
        var mapped = new int[baseline.Areas.Count + 1];
        int reached = 0;
        for (int index = 0; index < trial.Labels.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            int before = baseline.Labels[index];
            int after = trial.Labels[index];
            if (before == 0 || after == 0) continue;
            if (mapped[before] == after) continue;
            if (mapped[before] != 0) return false;
            mapped[before] = after;
            reached++;
        }
        return reached == baseline.Areas.Count;
    }

    private static void Carve(ConnectivityMap baseline, ConnectivityMap cliffs, int reach, WorldMap terrain, WorldTile[] tiles,
        Dictionary<int, WorldTile> previous, CancellationToken cancellationToken)
    {
        int width = terrain.Width;
        var parent = new int[terrain.TileCount];
        Array.Fill(parent, -1);
        var area = cliffs.Labels.ToArray();
        var represented = new bool[baseline.Areas.Count + 1];
        var frontier = new Queue<int>();
        var groups = Enumerable.Range(0, cliffs.Areas.Count + 1).ToArray();

        for (int index = 0; index < area.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (area[index] == 0) continue;
            represented[baseline.Labels[index]] = true;
            int x = index % width;
            int y = index / width;
            foreach (var (dx, dy) in Neighbors)
            {
                if (cliffs.AreaAt(x + dx, y + dy) != 0 || baseline.AreaAt(x + dx, y + dy) == 0) continue;
                frontier.Enqueue(index);
                break;
            }
        }

        foreach (var component in baseline.Areas)
            if (!represented[component.Id]) Paint(terrain.Index(component.Anchor.X, component.Anchor.Y));

        int visited = 0;
        // Grow each surviving area across terrain that was traversable at this clearance before cliffs.
        // When two fronts meet, only their joined path needs to be opened.
        while (frontier.TryDequeue(out int current))
        {
            if ((visited++ & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            int x = current % width;
            int y = current / width;
            int component = baseline.Labels[current];
            foreach (var (dx, dy) in Neighbors)
            {
                if (baseline.AreaAt(x + dx, y + dy) != component) continue;
                int next = terrain.Index(x + dx, y + dy);
                if (area[next] == 0)
                {
                    area[next] = area[current];
                    parent[next] = current;
                    frontier.Enqueue(next);
                    continue;
                }
                int from = Root(area[current]);
                int to = Root(area[next]);
                if (from == to) continue;
                for (int index = current; parent[index] >= 0; index = parent[index]) Paint(index);
                for (int index = next; parent[index] >= 0; index = parent[index]) Paint(index);
                groups[to] = from;
            }
        }

        void Paint(int index)
        {
            int x = index % width;
            int y = index / width;
            for (int row = y - reach; row <= y + reach; row++)
                for (int column = x - reach; column <= x + reach; column++)
                {
                    if (!terrain.IsCliff(column, row)) continue;
                    int cell = terrain.Index(column, row);
                    previous.Add(cell, tiles[cell]);
                    tiles[cell] = CrossingPlanner.Surface(tiles[cell], BiomeId.AncientRoad);
                }
        }

        int Root(int group)
        {
            while (groups[group] != group)
            {
                groups[group] = groups[groups[group]];
                group = groups[group];
            }
            return group;
        }
    }
}
