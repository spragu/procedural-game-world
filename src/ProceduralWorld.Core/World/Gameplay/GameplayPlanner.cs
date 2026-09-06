namespace ProceduralWorld.Core.World.Gameplay;

internal static class GameplayPlanner
{
    public static GameplayWorld Build(WorldMap terrain, WorldTile[] tiles, GameplayProfile profile, CancellationToken cancellationToken)
    {
        var scale = profile.GetScale(terrain);
        var crossings = CrossingPlanner.Build(terrain, tiles, profile, cancellationToken);
        var traversal = TraversalPlanner.Build(terrain, profile, cancellationToken);
        float routeRadius = Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f;
        var connections = ConnectivityMap.Build(traversal, routeRadius, cancellationToken);
        var entries = ChooseEntries();
        TilePosition entry = default;
        int entryArea = 0;
        bool foundSites = false;
        WorldRoute? primary = null;
        WorldRoute? alternate = null;
        TilePosition arena = default;
        TilePosition[] entrances = [];

        foreach (var landing in entries)
        {
            entry = landing;
            entryArea = connections.AreaAt(entry.X, entry.Y);
            var candidates = ArenaCandidates();
            foundSites |= candidates.Count > 0;
            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                primary = RoutePlanner.Find(traversal, entry, candidate, routeRadius, cancellationToken: cancellationToken);
                if (primary is null) continue;
                var excluded = ExcludePrimary(primary, candidate);
                if (excluded.Count == 0) continue;
                alternate = RoutePlanner.Find(traversal, entry, candidate, routeRadius, excluded, cancellationToken);
                if (alternate is null) continue;
                var firstEntrance = Entrance(primary, candidate);
                var secondEntrance = Entrance(alternate, candidate);
                if (Distance(firstEntrance, secondEntrance) < profile.ArenaExitWidth) continue;
                arena = candidate;
                entrances = [firstEntrance, secondEntrance];
                break;
            }
            if (entrances.Length == 2) break;
        }

        if (entrances.Length != 2 || primary is null || alternate is null)
            throw new GameplayGenerationException(!foundSites
                ? "No arena-sized construction site is reachable from the coastal entry. Reduce arena radius or physical extent, or try another seed."
                : "Arena sites were found, but none had two independent approaches. Try another seed, a smaller arena, or a smaller physical extent.");

        var reservations = new byte[terrain.TileCount];
        RegionTheme theme = RegionPlanner.ThemeOf(terrain[arena.X, arena.Y], scale.TileSize);
        float floor = terrain[arena.X, arena.Y].Elevation;
        PaintDisk(arena, profile.ArenaRadius, (index, _) =>
        {
            tiles[index] = CrossingPlanner.Surface(tiles[index], BiomeId.RuinCourt, elevation: floor);
            reservations[index] |= (byte)GameplayReservation.Arena;
        });

        BuildRoad(primary, GameplayReservation.PrimaryRoute);
        BuildRoad(alternate, GameplayReservation.AlternateRoute);
        PaintDisk(entry, profile.MinimumRouteWidth * 2f, (index, _) =>
        {
            reservations[index] |= (byte)(GameplayReservation.Starter | GameplayReservation.NoSpawn);
            tiles[index] = CrossingPlanner.Surface(tiles[index], tiles[index].Biome,
                danger: Math.Min(tiles[index].Danger, MathF.Floor(profile.MaximumStarterDanger * 255f) / 255f));
        });
        foreach (var crossing in crossings)
        {
            PaintDisk(crossing.Center, crossing.Width + profile.PlayerRadius, (index, _) =>
                reservations[index] |= (byte)(GameplayReservation.Crossing | GameplayReservation.NoSpawn));
        }

        RefreshSlopes();
        traversal = TraversalPlanner.Build(terrain, profile, cancellationToken);
        var regions = RegionPlanner.Build(traversal, entry, cancellationToken);
        var routes = new[] { primary with { Name = "Meridian approach" }, alternate with { Name = "Outer approach" } };
        float minimumClearance = float.MaxValue;
        foreach (var route in routes)
        {
            for (int index = 0; index < route.Tiles.Count; index++)
            {
                var tile = route.Tiles[index];
                minimumClearance = Math.Min(minimumClearance, traversal.ClearanceAt(tile.X, tile.Y));
                if (!traversal.CanOccupy(tile.X, tile.Y, routeRadius) ||
                    (index > 0 && !traversal.CanStep(route.Tiles[index - 1], tile, routeRadius)))
                    throw new GameplayGenerationException("Constructed terrain failed final route clearance validation.");
            }
        }

        float arenaClearance = traversal.ClearanceAt(arena.X, arena.Y);
        if (arenaClearance < profile.ArenaRadius + profile.PlayerRadius || regions.RegionAt(arena.X, arena.Y) == 0)
            throw new GameplayGenerationException("Constructed arena failed final reachability or clearance validation.");
        foreach (var entrance in entrances)
            if (!traversal.CanOccupy(entrance.X, entrance.Y, profile.ArenaExitWidth / 2f))
                throw new GameplayGenerationException("Constructed arena failed exit-width validation.");

        int playableTiles = regions.Regions.Sum(region => region.TileCount);
        var quality = new GameplayQualityReport(regions.Connectivity.WalkableTiles, playableTiles,
            regions.Connectivity.Areas.Count - 1, regions.Regions.Count, crossings.Count,
            minimumClearance, arenaClearance, terrain[entry.X, entry.Y].Danger);
        return new GameplayWorld(regions, entry,
            new WorldLandmark($"{RegionPlanner.ThemeName(theme)} Court", arena, profile.ArenaRadius, Array.AsReadOnly(entrances)),
            routes, crossings, reservations, quality);

        List<TilePosition> ChooseEntries()
        {
            var selected = new List<TilePosition>();
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int best = -1;
                int largestArea = 0;
                float bestScore = float.MaxValue;
                for (int index = 0; index < terrain.TileCount; index++)
                {
                    if (index % terrain.Width == 0) cancellationToken.ThrowIfCancellationRequested();
                    int area = connections.Labels[index];
                    var tile = terrain.Tiles[index];
                    if (area == 0 || tile.ShoreDistance * scale.TileSize > profile.WorldExtent * 0.125f) continue;
                    var position = new TilePosition(index % terrain.Width, index / terrain.Width);
                    if (traversal.ClearanceAt(position.X, position.Y) < profile.MinimumRouteWidth * 3f) continue;
                    bool tooClose = false;
                    foreach (var previous in selected)
                        if (Distance(position, previous) < profile.MinimumLandmarkDistance) { tooClose = true; break; }
                    if (tooClose) continue;
                    int count = connections.Areas[area - 1].TileCount;
                    float score = tile.ShoreDistance * scale.TileSize + tile.Danger * profile.WorldExtent;
                    if (count < largestArea || (count == largestArea && score >= bestScore)) continue;
                    largestArea = count;
                    bestScore = score;
                    best = index;
                }
                if (best < 0) break;
                selected.Add(new(best % terrain.Width, best / terrain.Width));
            }
            if (selected.Count == 0) throw new GameplayGenerationException("No coastal entry has enough staging space. Reduce physical extent or try another seed.");
            return selected;
        }

        List<TilePosition> ArenaCandidates()
        {
            var suitable = new List<(TilePosition Position, float Score)>();
            foreach (int index in CandidateGrid.Indices(terrain.Width, terrain.Height, 8192, cancellationToken))
            {
                if (connections.Labels[index] != entryArea) continue;
                var position = new TilePosition(index % terrain.Width, index / terrain.Width);
                float distance = Distance(position, entry);
                if (distance < profile.MinimumLandmarkDistance ||
                    traversal.ClearanceAt(position.X, position.Y) < profile.ArenaRadius + profile.PlayerRadius + routeRadius) continue;
                float score = Math.Abs(distance - profile.MinimumLandmarkDistance * 1.8f) +
                    Math.Abs(terrain.Tiles[index].Danger - 0.4f) * profile.WorldExtent * 0.15f;
                suitable.Add((position, score));
            }
            var selected = new List<TilePosition>();
            foreach (var candidate in suitable.OrderBy(candidate => candidate.Score).ThenBy(candidate => candidate.Position.Y).ThenBy(candidate => candidate.Position.X))
            {
                if (selected.Any(previous => Distance(previous, candidate.Position) < profile.ArenaRadius * 2f)) continue;
                selected.Add(candidate.Position);
                if (selected.Count == 3) break;
            }
            return selected;
        }

        HashSet<int> ExcludePrimary(WorldRoute route, TilePosition center)
        {
            var excluded = new HashSet<int>();
            int radius = Math.Max((int)MathF.Ceiling(profile.MinimumRouteWidth / scale.TileSize),
                (int)MathF.Ceiling(profile.ArenaExitWidth / scale.TileSize) - 1);
            foreach (var position in route.Tiles)
            {
                if (Distance(position, entry) <= profile.MinimumRouteWidth * 3f ||
                    Distance(position, center) <= profile.ArenaRadius * 0.4f) continue;
                for (int offsetY = -radius; offsetY <= radius; offsetY++)
                    for (int offsetX = -radius; offsetX <= radius; offsetX++)
                        if (terrain.InBounds(position.X + offsetX, position.Y + offsetY))
                            excluded.Add(terrain.Index(position.X + offsetX, position.Y + offsetY));
            }
            return excluded;
        }

        TilePosition Entrance(WorldRoute route, TilePosition center) =>
            route.Tiles.First(position => Distance(position, center) <= profile.ArenaRadius);

        void BuildRoad(WorldRoute route, GameplayReservation reservation)
        {
            foreach (var position in route.Tiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                PaintDisk(position, profile.MinimumRouteWidth / 2f + profile.PlayerRadius, (index, target) =>
                {
                    if (Distance(target, arena) > profile.ArenaRadius - profile.ArenaExitWidth)
                        reservations[index] |= (byte)GameplayReservation.NoSpawn;
                });
                PaintDisk(position, profile.MinimumRouteWidth / 2f, (index, _) =>
                {
                    reservations[index] |= (byte)reservation;
                    var tile = tiles[index];
                    if (tile.Biome is BiomeId.RiverBridge or BiomeId.RuinCourt || !Biomes.Get(tile.Biome).IsPassable) return;
                    tiles[index] = CrossingPlanner.Surface(tile, BiomeId.AncientRoad);
                });
            }
        }

        void PaintDisk(TilePosition center, float radius, Action<int, TilePosition> paint)
        {
            int cells = (int)MathF.Ceiling(radius / scale.TileSize);
            for (int row = Math.Max(0, center.Y - cells); row <= Math.Min(terrain.Height - 1, center.Y + cells); row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int column = Math.Max(0, center.X - cells); column <= Math.Min(terrain.Width - 1, center.X + cells); column++)
                {
                    var position = new TilePosition(column, row);
                    if (Distance(position, center) <= radius) paint(terrain.Index(column, row), position);
                }
            }
        }

        float Distance(TilePosition first, TilePosition second) =>
            MathF.Sqrt(CrossingPlanner.SquaredDistance(first, second)) * scale.TileSize;

        void RefreshSlopes()
        {
            for (int row = 0; row < terrain.Height; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int column = 0; column < terrain.Width; column++)
                {
                    float deltaX = (terrain.Clamped(column + 1, row).Elevation - terrain.Clamped(column - 1, row).Elevation) * 0.5f;
                    float deltaY = (terrain.Clamped(column, row + 1).Elevation - terrain.Clamped(column, row - 1).Elevation) * 0.5f;
                    int index = terrain.Index(column, row);
                    if (tiles[index].Biome == BiomeId.RiverBridge)
                        reservations[index] |= (byte)(GameplayReservation.Crossing | GameplayReservation.NoSpawn);
                    tiles[index] = CrossingPlanner.Surface(tiles[index], tiles[index].Biome, slope: MathF.Sqrt(deltaX * deltaX + deltaY * deltaY));
                }
            }
        }
    }
}