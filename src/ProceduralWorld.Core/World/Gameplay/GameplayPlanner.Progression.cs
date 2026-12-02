namespace ProceduralWorld.Core.World.Gameplay;

internal static partial class GameplayPlanner
{
    private static ProgressionLayout PlanProgression(CrossingLayout prepared, GameplayPassContext context)
    {
        var (terrain, tiles, profile) = prepared.Input;
        var scale = profile.GetScale(terrain);
        var crossings = prepared.Crossings;
        var traversal = prepared.Traversal;
        var cancellationToken = context.CancellationToken;
        var foundations = TraversalPlanner.BuildForFoundations(terrain, profile, cancellationToken);
        float routeRadius = RouteRadius(profile);
        float planningRadius = routeRadius + Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth);
        var connections = ConnectivityMap.Build(traversal, routeRadius, cancellationToken);
        var dangerLayout = DangerSourceLayout.From(terrain);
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
                        candidateLandmarks = ProgressionPlanner.Plan(foundations, mainRoute,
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

        return new(prepared.Input, crossings, searchWorkspace, entry, primary, alternate, arena, entrances,
            landmarks, placementAttempts);

        List<TilePosition> ChooseEntries()
        {
            var destinations = new List<(TilePosition Position, float Score)>?[connections.Areas.Count + 1];
            foreach (int index in CandidateGrid.Indices(terrain.Width, terrain.Height, 8192, cancellationToken))
            {
                int area = connections.Labels[index];
                if (area == 0) continue;
                var position = new TilePosition(index % terrain.Width, index / terrain.Width);
                if (!WorldArchetypes.AllowsEndgame(terrain, position) ||
                    !foundations.CanOccupy(position.X, position.Y, profile.ArenaRadius + profile.PlayerRadius)) continue;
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
                    if (!foundations.CanOccupy(position.X, position.Y,
                        Math.Max(profile.MinimumRouteWidth * 3f, profile.MinimumRouteWidth * 2f + profile.PlayerRadius))) continue;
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
                    float inwardShortfall = dangerLayout is null
                        ? Math.Max(0f, CenterDistance(terrain, scale, destinationPosition) / 0.65f - CenterDistance(terrain, scale, position))
                        : Math.Max(0f, profile.MinimumLandmarkDistance * 2f - Distance(position, destinationPosition));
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
                if (distance < profile.MinimumLandmarkDistance || !WorldArchetypes.AllowsEndgame(terrain, position) ||
                    !foundations.CanOccupy(position.X, position.Y, profile.ArenaRadius + profile.PlayerRadius)) continue;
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

        float DestinationScore(TilePosition position)
        {
            float targetDistance = dangerLayout is null ? CenterDistance(terrain, scale, position)
                : MathF.Sqrt(dangerLayout.Nearest(position).DistanceSquared) * profile.WorldExtent;
            return targetDistance + (1f - terrain[position.X, position.Y].Danger) * profile.WorldExtent * 0.5f;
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

        float Distance(TilePosition first, TilePosition second) =>
            MathF.Sqrt(CrossingPlanner.SquaredDistance(first, second)) * scale.TileSize;
    }
}
