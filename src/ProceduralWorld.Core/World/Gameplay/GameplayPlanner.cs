namespace ProceduralWorld.Core.World.Gameplay;

internal static class GameplayPlanner
{
    public static GameplayWorld Build(WorldMap terrain, WorldTile[] tiles, GameplayProfile profile, CancellationToken cancellationToken)
    {
        var scale = profile.GetScale(terrain);
        var crossings = CrossingPlanner.Build(terrain, tiles, profile, cancellationToken);
        var traversal = TraversalPlanner.Build(terrain, profile, cancellationToken);
        float routeRadius = Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f;
        float planningRadius = routeRadius + Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth);
        var connections = ConnectivityMap.Build(traversal, routeRadius, cancellationToken);
        var entries = ChooseEntries();
        var searchWorkspace = new RouteSearchWorkspace(terrain.TileCount);
        TilePosition entry = default;
        int entryArea = 0;
        bool foundSites = false;
        WorldRoute? primary = null;
        WorldRoute? alternate = null;
        TilePosition arena = default;
        TilePosition[] entrances = [];
        WorldLandmark[]? landmarks = null;
        int primaryFailures = 0;
        int alternateFailures = 0;
        int entranceFailures = 0;
        int placementAttempts = 0;

        foreach (var landing in entries)
        {
            entry = landing;
            entryArea = connections.AreaAt(entry.X, entry.Y);
            var candidates = ArenaCandidates();
            foundSites |= candidates.Count > 0;
            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                placementAttempts++;
                primary = RoutePlanner.FindWithWorkspace(traversal, entry, candidate, planningRadius, searchWorkspace, cancellationToken: cancellationToken)
                    ?? RoutePlanner.FindWithWorkspace(traversal, entry, candidate, routeRadius, searchWorkspace, cancellationToken: cancellationToken);
                if (primary is null) { primaryFailures++; continue; }
                var mainRoute = primary;
                var excluded = ExcludePrimary(primary, candidate);
                if (excluded.Count == 0) { alternateFailures++; continue; }
                WorldLandmark[]? candidateLandmarks = null;
                TilePosition[] candidateEntrances = [];
                alternate = RoutePlanner.FindWithWorkspace(traversal, entry, candidate, routeRadius, searchWorkspace, excluded,
                    cancellationToken: cancellationToken);
                if (alternate is null)
                    alternate = CrossingPlanner.TryRepair(traversal, tiles, entry, candidate, excluded, crossings,
                        AcceptLayout, cancellationToken, searchWorkspace);
                else if (!AcceptLayout(alternate, null)) continue;
                if (alternate is null) { alternateFailures++; continue; }
                arena = candidate;
                landmarks = candidateLandmarks;
                entrances = candidateEntrances;
                break;

                bool AcceptLayout(WorldRoute route, WorldCrossing? trial)
                {
                    var firstEntrance = Entrance(mainRoute, candidate);
                    var secondEntrance = Entrance(route, candidate);
                    if (Distance(firstEntrance, secondEntrance) < profile.ArenaExitWidth) { entranceFailures++; return false; }
                    try
                    {
                        IReadOnlyList<WorldCrossing> plannedCrossings = trial is null ? crossings : crossings.Append(trial).ToArray();
                        candidateLandmarks = ProgressionPlanner.Plan(traversal, mainRoute,
                            new WorldLandmark("Meridian Heart", candidate, profile.ArenaRadius,
                                Array.AsReadOnly(new[] { firstEntrance, secondEntrance })), cancellationToken, plannedCrossings);
                    }
                    catch (GameplayGenerationException)
                    {
                        entranceFailures++;
                        return false;
                    }
                    candidateEntrances = [firstEntrance, secondEntrance];
                    return true;
                }
            }
            if (entrances.Length == 2) break;
        }

        if (entrances.Length != 2 || primary is null || alternate is null || landmarks is null)
        {
            var failure = new GameplayGenerationException(!foundSites
                ? "No arena-sized construction site is reachable from the coastal entry. Reduce arena radius or physical extent, or try another seed."
                : "Arena sites were found, but none had two independent approaches. Try another seed, a smaller arena, or a smaller physical extent.");
            failure.Data["PrimaryRouteFailures"] = primaryFailures;
            failure.Data["AlternateRouteFailures"] = alternateFailures;
            failure.Data["EntranceSeparationFailures"] = entranceFailures;
            throw failure;
        }

        var reservations = new byte[terrain.TileCount];
        traversal = TraversalPlanner.Build(terrain, profile, cancellationToken);
        float startDanger = Math.Min(terrain[entry.X, entry.Y].Danger, profile.MaximumStarterDanger);
        float endgameDanger = landmarks[^1].TargetDanger;
        foreach (var landmark in landmarks)
        {
            float floor = terrain[landmark.Center.X, landmark.Center.Y].Elevation;
            PaintDisk(landmark.Center, landmark.Radius, (index, position) =>
            {
                var surface = LandmarkTemplate.SurfaceAt(landmark,
                    (position.X - landmark.Center.X) * scale.TileSize, (position.Y - landmark.Center.Y) * scale.TileSize, scale.TileSize);
                tiles[index] = CrossingPlanner.Surface(tiles[index], surface ?? tiles[index].Biome,
                    elevation: surface.HasValue ? floor : tiles[index].Elevation, danger: landmark.TargetDanger);
                reservations[index] |= (byte)GameplayReservation.Arena;
            });
        }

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
            int padding = (int)MathF.Ceiling((crossing.Width / 2f + profile.PlayerRadius) / scale.TileSize);
            int minX = Math.Max(0, Math.Min(crossing.From.X, crossing.To.X) - padding);
            int maxX = Math.Min(terrain.Width - 1, Math.Max(crossing.From.X, crossing.To.X) + padding);
            int minY = Math.Max(0, Math.Min(crossing.From.Y, crossing.To.Y) - padding);
            int maxY = Math.Min(terrain.Height - 1, Math.Max(crossing.From.Y, crossing.To.Y) + padding);
            for (int row = minY; row <= maxY; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int column = minX; column <= maxX; column++)
                    if (crossing.DistanceTo(new TilePosition(column, row), scale.TileSize) <= profile.PlayerRadius)
                        reservations[terrain.Index(column, row)] |= (byte)(GameplayReservation.Crossing | GameplayReservation.NoSpawn);
            }
        }
        foreach (var landmark in landmarks)
            foreach (var entrance in landmark.Entrances)
                PaintDisk(entrance, profile.ArenaExitWidth / 2f, (index, _) => reservations[index] |= (byte)GameplayReservation.NoSpawn);

        WorldRoadNetwork? roadNetwork = null;
        if (profile.CoastalLandingCount > 0)
            roadNetwork = RoadNetworkConstruction.Build(terrain, tiles, profile, entry, landmarks[^1],
                profile.CoastalLandingCount, searchWorkspace, cancellationToken, reservations);
        RefreshSlopes();
        traversal = TraversalPlanner.Build(terrain, profile, cancellationToken);
        var regions = RegionPlanner.Build(traversal, entry, cancellationToken);
        if (roadNetwork is not null)
        {
            roadNetwork = roadNetwork with
            {
                Nodes = Array.AsReadOnly(roadNetwork.Nodes.Select(node => node with { RegionId = regions.RegionAt(node.Position.X, node.Position.Y) }).ToArray()),
                Landings = Array.AsReadOnly(roadNetwork.Landings.Select(landing => landing with { RegionId = regions.RegionAt(landing.Center.X, landing.Center.Y) }).ToArray()),
            };
            if (roadNetwork.Landings.Any(landing => landing.RegionId == 0))
                throw new GameplayGenerationException("A coastal landing is disconnected from the playable regions.");
        }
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
        foreach (var landmark in landmarks)
        {
            if (regions.RegionAt(landmark.Center.X, landmark.Center.Y) == 0 ||
                !traversal.CanOccupy(landmark.Center.X, landmark.Center.Y, landmark.Radius + profile.PlayerRadius))
                throw new GameplayGenerationException("A progression landmark failed final clearance or reachability validation.");
            foreach (var entrance in landmark.Entrances)
                if (!traversal.CanOccupy(entrance.X, entrance.Y, profile.ArenaExitWidth / 2f))
                    throw new GameplayGenerationException("A progression landmark failed final entrance validation.");
        }

        var sites = SitePlanner.Build(regions, tiles, reservations, entry, cancellationToken);
        var encounters = EncounterPlanner.Build(regions, reservations, landmarks, sites, cancellationToken);
        int playableTiles = regions.Regions.Sum(region => region.TileCount);
        var quality = new GameplayQualityReport(regions.Connectivity.WalkableTiles, playableTiles,
            regions.Connectivity.Areas.Count - 1, regions.Regions.Count, crossings.Count,
            minimumClearance, arenaClearance, terrain[entry.X, entry.Y].Danger, placementAttempts,
            crossings.Count(crossing => crossing.IsRouteRepair), landmarks.Length, terrain[arena.X, arena.Y].Danger,
            CenterDistance(arena), primary.Length, sites.Length,
            sites.Count(site => site.Kind == WorldSiteKind.PublicEvent), sites.Count(site => site.Kind == WorldSiteKind.DungeonEntrance),
            encounters.Length, encounters.Sum(encounter => encounter.SpawnPoints.Count),
            roadNetwork?.Landings.Count ?? 1, roadNetwork?.Roads.Count ?? 0,
            roadNetwork?.RegionalLoop.Length ?? 0f, roadNetwork?.ApproachTravelRatio ?? 1f);
        return new GameplayWorld(regions, entry, landmarks[^1], routes, crossings, reservations, quality, landmarks, sites, encounters, roadNetwork);

        List<TilePosition> ChooseEntries()
        {
            var destinations = new List<(TilePosition Position, float Score)>?[connections.Areas.Count + 1];
            foreach (int index in CandidateGrid.Indices(terrain.Width, terrain.Height, 8192, cancellationToken))
            {
                int area = connections.Labels[index];
                if (area == 0) continue;
                var position = new TilePosition(index % terrain.Width, index / terrain.Width);
                if (traversal.ClearanceAt(position.X, position.Y) < profile.ArenaRadius + profile.PlayerRadius) continue;
                (destinations[area] ??= []).Add((position, DestinationScore(position)));
            }
            foreach (var choices in destinations)
                choices?.Sort((first, second) => first.Score != second.Score ? first.Score.CompareTo(second.Score)
                    : first.Position.Y != second.Position.Y ? first.Position.Y.CompareTo(second.Position.Y)
                    : first.Position.X.CompareTo(second.Position.X));
            var selected = new List<TilePosition>();
            for (int attempt = 0; attempt < 6; attempt++)
            {
                int best = -1;
                float bestDestination = float.MaxValue;
                float bestScore = float.MaxValue;
                for (int index = 0; index < terrain.TileCount; index++)
                {
                    if (index % terrain.Width == 0) cancellationToken.ThrowIfCancellationRequested();
                    int area = connections.Labels[index];
                    var tile = terrain.Tiles[index];
                    var choices = destinations[area];
                    if (area == 0 || choices is null ||
                        tile.ShoreDistance * scale.TileSize > profile.WorldExtent * 0.125f) continue;
                    var position = new TilePosition(index % terrain.Width, index / terrain.Width);
                    if (traversal.ClearanceAt(position.X, position.Y) < profile.MinimumRouteWidth * 3f) continue;
                    bool tooClose = false;
                    foreach (var previous in selected)
                        if (Distance(position, previous) < profile.MinimumLandmarkDistance) { tooClose = true; break; }
                    if (tooClose) continue;
                    float destinationScore = float.MaxValue;
                    TilePosition destinationPosition = default;
                    foreach (var destination in choices)
                    {
                        if (Distance(position, destination.Position) < profile.MinimumLandmarkDistance) continue;
                        destinationScore = destination.Score;
                        destinationPosition = destination.Position;
                        break;
                    }
                    if (destinationScore == float.MaxValue) continue;
                    // A landing deep inside a coastal inlet leaves little inward travel to the court.
                    float inwardShortfall = Math.Max(0f, CenterDistance(destinationPosition) / 0.65f - CenterDistance(position));
                    float score = tile.ShoreDistance * scale.TileSize + tile.Danger * profile.WorldExtent + 2f * inwardShortfall;
                    if (destinationScore > bestDestination ||
                        (destinationScore == bestDestination && score >= bestScore)) continue;
                    bestDestination = destinationScore;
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
                    traversal.ClearanceAt(position.X, position.Y) < profile.ArenaRadius + profile.PlayerRadius) continue;
                suitable.Add((position, DestinationScore(position)));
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

        float DestinationScore(TilePosition position) =>
            CenterDistance(position) + (1f - terrain[position.X, position.Y].Danger) * profile.WorldExtent * 0.5f;

        float CenterDistance(TilePosition position)
        {
            float centerX = (position.X + 0.5f - terrain.Width * 0.5f) * scale.TileSize;
            float centerY = (position.Y + 0.5f - terrain.Height * 0.5f) * scale.TileSize;
            return MathF.Sqrt(centerX * centerX + centerY * centerY);
        }

        HashSet<int> ExcludePrimary(WorldRoute route, TilePosition center)
        {
            int radius = Math.Max((int)MathF.Ceiling(profile.MinimumRouteWidth / scale.TileSize),
                (int)MathF.Ceiling(profile.ArenaExitWidth / scale.TileSize) - 1);
            float sharedInterior = Math.Max(profile.ArenaRadius * 0.4f, (MathF.Sqrt(2f) * radius + 1f) * scale.TileSize);
            var centers = route.Tiles.Where(position => Distance(position, entry) > profile.MinimumRouteWidth * 3f &&
                Distance(position, center) > sharedInterior);
            return CorridorRasterizer.ExpandSquares(terrain, centers, radius, cancellationToken);
        }

        TilePosition Entrance(WorldRoute route, TilePosition center) =>
            route.Tiles.First(position => Distance(position, center) <= profile.ArenaRadius);

        void BuildRoad(WorldRoute route, GameplayReservation reservation)
        {
            float distanceAlong = 0f;
            for (int pathIndex = 0; pathIndex < route.Tiles.Count; pathIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var position = route.Tiles[pathIndex];
                if (pathIndex > 0) distanceAlong += Distance(route.Tiles[pathIndex - 1], position);
                float danger = ProgressionPlanner.DangerAt(distanceAlong / Math.Max(route.Length, scale.TileSize), startDanger, endgameDanger);
                PaintDisk(position, profile.MinimumRouteWidth / 2f + profile.PlayerRadius, (index, target) =>
                {
                    bool courtInterior = false;
                    foreach (var landmark in landmarks)
                    {
                        if (Distance(target, landmark.Center) > Math.Max(profile.PlayerRadius, landmark.Radius - profile.ArenaExitWidth)) continue;
                        courtInterior = true;
                        break;
                    }
                    if (!courtInterior)
                        reservations[index] |= (byte)GameplayReservation.NoSpawn;
                });
                PaintDisk(position, profile.MinimumRouteWidth / 2f, (index, _) =>
                {
                    reservations[index] |= (byte)reservation;
                    var tile = tiles[index];
                    if ((reservations[index] & (byte)GameplayReservation.Arena) != 0 || !Biomes.Get(tile.Biome).IsPassable) return;
                    tiles[index] = CrossingPlanner.Surface(tile, tile.Biome == BiomeId.RiverBridge ? BiomeId.RiverBridge : BiomeId.AncientRoad, danger: danger);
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
