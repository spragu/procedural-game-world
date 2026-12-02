namespace ProceduralWorld.Core.World.Gameplay;

internal static class RoadNetworkPlanner
{
    private readonly record struct Candidate(TilePosition Position, double Angle, double Radius);

    public static WorldRoadNetwork Plan(TraversalMap traversal, TilePosition entry, WorldLandmark core,
        int landingCount, RouteSearchWorkspace workspace, CancellationToken cancellationToken)
        => Plan(traversal, traversal, entry, core, landingCount, workspace, null, cancellationToken);

    internal static WorldRoadNetwork Plan(TraversalMap traversal, TraversalMap naturalTraversal,
        TilePosition entry, WorldLandmark core, int landingCount, RouteSearchWorkspace workspace,
        Func<TilePosition, bool>? landingAllowed, CancellationToken cancellationToken, GameplayConstructionProfile? timings = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(landingCount, 3);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(landingCount, 8);
        cancellationToken.ThrowIfCancellationRequested();
        var terrain = traversal.Terrain;
        var profile = traversal.Profile;
        float tileSize = traversal.Scale.TileSize;
        float routeRadius = profile.MinimumRouteWidth / 2f + profile.PlayerRadius;
        var searchGrid = profile.UseCoarseRoadSearch ? new RoadSearchGrid(traversal, routeRadius) : null;
        float safeRadius = profile.MinimumRouteWidth * 2f;
        ConnectivityMap connectivity;
        using (timings?.Measure("road connectivity"))
            connectivity = ConnectivityMap.Build(traversal, routeRadius, cancellationToken);
        int coreArea = connectivity.AreaAt(core.Center.X, core.Center.Y);
        if (coreArea == 0 || connectivity.AreaAt(entry.X, entry.Y) != coreArea)
            throw new GameplayGenerationException("The road network requires a connected coastal entry and core.");
        var dangerLayout = DangerSourceLayout.From(terrain);
        var loopCenter = dangerLayout?.LoopCenter() ?? core.Center;
        var primaryCore = new WorldRoadNode(0, core.Name, RoadNodeKind.Core, core.Center);
        var sourceNodes = dangerLayout is null ? [primaryCore] : FindSourceNodes(dangerLayout);
        double axisX = terrain.Width / 2.0;
        double axisY = terrain.Height / 2.0;
        double orientation = Polar(entry).Angle;
        double sector = Math.Tau / landingCount;
        var candidates = new List<Candidate>();
        foreach (int index in CandidateGrid.Indices(terrain.Width, terrain.Height, 65536, cancellationToken))
        {
            if (connectivity.Labels[index] != coreArea) continue;
            var position = new TilePosition(index % terrain.Width, index / terrain.Width);
            if (!naturalTraversal.CanOccupy(position.X, position.Y, routeRadius)) continue;
            if (Distance(position, core.Center) <= core.Radius + profile.MinimumRouteWidth * 2f) continue;
            candidates.Add(Polar(position));
        }

        int missingJunctions = 0;
        int blockedArcs = 0;
        int invalidLoops = 0;
        int missingCoasts = 0;
        int unbalanced = 0;
        foreach (bool allowUpstreamDetours in new[] { false, true })
        foreach (double ringRadius in new[] { 0.5, 0.4, 0.3, 0.6, 0.24 })
        foreach (double rotation in new[] { 0.0, sector * 0.2, -sector * 0.2 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Broader arc bounds give a blocked road room to reach an upstream crossing.
            double arcMinRadius = ringRadius * (allowUpstreamDetours ? 0.28 : 0.45);
            double arcMaxRadius = ringRadius * (allowUpstreamDetours ? 2.4 : 1.85);
            double arcPadding = sector * (allowUpstreamDetours ? 0.25 : 0.12);
            var junctions = new Candidate[landingCount];
            bool fits = true;
            for (int slot = 0; slot < landingCount; slot++)
            {
                double angle = orientation + rotation + sector * slot;
                var choices = candidates.Where(candidate => AngleDistance(candidate.Angle, angle) < sector * 0.16 &&
                        candidate.Radius >= ringRadius * 0.75 && candidate.Radius <= ringRadius * 1.25)
                    .OrderBy(candidate => Math.Abs(candidate.Radius - ringRadius) + AngleDistance(candidate.Angle, angle) * 0.5)
                    .ThenBy(candidate => candidate.Position.Y).ThenBy(candidate => candidate.Position.X).Take(1).ToArray();
                if (choices.Length == 0) { missingJunctions++; fits = false; break; }
                junctions[slot] = choices[0];
            }
            if (!fits) continue;
            var nodes = new List<WorldRoadNode>(sourceNodes.OrderBy(node => node.Id));
            var roads = new List<WorldRoad>();
            var loopTiles = new List<TilePosition>();
            var used = new HashSet<int>();
            for (int slot = 0; slot < landingCount; slot++)
            {
                var start = junctions[slot];
                var end = junctions[(slot + 1) % landingCount];
                double span = PositiveAngle(end.Angle - start.Angle);
                used.Remove(terrain.Index(start.Position.X, start.Position.Y));
                used.Remove(terrain.Index(end.Position.X, end.Position.Y));
                WorldRoute? route;
                using (timings?.Measure("regional arc searches"))
                    route = Search(start.Position, end.Position,
                        position =>
                        {
                            var polar = Polar(position);
                            double angle = PositiveAngle(polar.Angle - start.Angle);
                            return Distance(position, core.Center) > core.Radius + profile.MinimumRouteWidth * 2f &&
                                polar.Radius >= arcMinRadius && polar.Radius <= arcMaxRadius &&
                                (angle <= span + arcPadding || angle >= Math.Tau - arcPadding ||
                                    Distance(position, start.Position) <= profile.MinimumRouteWidth ||
                                    Distance(position, end.Position) <= profile.MinimumRouteWidth);
                        }, used);
                if (route is null) { blockedArcs++; fits = false; break; }
                roads.Add(new(roads.Count + 1, slot + 1, (slot + 1) % landingCount + 1, RoadKind.RegionalLoop,
                    route with { Name = $"Regional circuit {slot + 1}" }));
                loopTiles.AddRange(slot == 0 ? route.Tiles : route.Tiles.Skip(1));
                foreach (var position in route.Tiles) used.Add(terrain.Index(position.X, position.Y));
                nodes.Add(new(slot + 1, $"Regional junction {slot + 1}", RoadNodeKind.RegionalJunction, start.Position));
            }
            if (!fits) continue;
            if (!IsSimpleLoop(loopTiles, loopCenter)) { invalidLoops++; continue; }
            var landings = new List<WorldLanding>();
            for (int slot = 0; slot < landingCount; slot++)
            {
                var junction = junctions[slot];
                double angle = orientation + sector * slot;
                WorldRoute? inward = null;
                if (dangerLayout is null)
                {
                    using (timings?.Measure("interior approach searches"))
                        inward = Search(junction.Position, core.Center);
                    if (inward is null) { fits = false; break; }
                }
                var coastCandidates = slot == 0 ? new[] { Polar(entry) } : candidates
                    .Where(candidate => AngleDistance(candidate.Angle, angle) <= sector * (allowUpstreamDetours ? 0.62 : 0.46) &&
                        candidate.Radius > junction.Radius &&
                        naturalTraversal.ClearanceAt(candidate.Position.X, candidate.Position.Y) >= safeRadius + profile.PlayerRadius &&
                        terrain[candidate.Position.X, candidate.Position.Y].ShoreDistance * tileSize <= profile.WorldExtent * 0.125f &&
                        landings.All(landing => Distance(landing.Center, candidate.Position) >= profile.MinimumLandmarkDistance))
                    .OrderBy(candidate => terrain[candidate.Position.X, candidate.Position.Y].ShoreDistance * tileSize +
                        terrain[candidate.Position.X, candidate.Position.Y].Danger * profile.WorldExtent * 0.2f +
                        AngleDistance(candidate.Angle, angle) * profile.WorldExtent * 0.1f)
                    .ThenBy(candidate => candidate.Position.Y).ThenBy(candidate => candidate.Position.X)
                    .Take(allowUpstreamDetours ? 48 : 24).ToArray();
                WorldRoute? coastal = null;
                Candidate landingCandidate = default;
                int destinationId = 0;
                var inwardRoutes = dangerLayout is null ? null : new Dictionary<int, WorldRoute?>();
                foreach (var candidate in coastCandidates)
                {
                    if (landingAllowed?.Invoke(candidate.Position) == false) continue;
                    var destination = sourceNodes[dangerLayout?.Nearest(candidate.Position).Index ?? 0];
                    if (inwardRoutes is not null && !inwardRoutes.TryGetValue(destination.Id, out inward))
                    {
                        using (timings?.Measure("interior approach searches"))
                            inward = Search(junction.Position, destination.Position);
                        inwardRoutes.Add(destination.Id, inward);
                    }
                    if (inward is null) continue;
                    using (timings?.Measure("coastal approach searches"))
                        coastal = Search(candidate.Position, junction.Position,
                            position => Distance(position, core.Center) > core.Radius + profile.MinimumRouteWidth);
                    if (coastal is null) continue;
                    float travel = coastal.TravelSeconds + inward.TravelSeconds;
                    if (landings.Count > 0 && Math.Max(travel, landings.Max(landing => landing.TravelSecondsToCore)) /
                        Math.Max(0.01f, Math.Min(travel, landings.Min(landing => landing.TravelSecondsToCore))) > 3f)
                    {
                        coastal = null;
                        continue;
                    }
                    landingCandidate = candidate;
                    destinationId = destination.Id;
                    break;
                }
                if (coastal is null || inward is null) { missingCoasts++; fits = false; break; }
                int landingId = landingCount + slot + 1;
                string name = $"Coastal landing {slot + 1}";
                nodes.Add(new(landingId, name, RoadNodeKind.Landing, landingCandidate.Position));
                roads.Add(new(roads.Count + 1, landingId, slot + 1, RoadKind.CoastalApproach,
                    coastal with { Name = $"Coastal approach {slot + 1}" }));
                roads.Add(new(roads.Count + 1, slot + 1, destinationId, RoadKind.InwardApproach,
                    inward with { Name = $"Interior approach {slot + 1}" }));
                landings.Add(new(slot + 1, landingId, name, landingCandidate.Position, safeRadius,
                    coastal.TravelSeconds + inward.TravelSeconds));
            }
            if (!fits) continue;
            float shortest = landings.Min(landing => landing.TravelSecondsToCore);
            float ratio = landings.Max(landing => landing.TravelSecondsToCore) / Math.Max(0.01f, shortest);
            if (ratio > 3f) { unbalanced++; continue; }
            float loopLength = roads.Where(road => road.Kind == RoadKind.RegionalLoop).Sum(road => road.Route.Length);
            return new WorldRoadNetwork(nodes.AsReadOnly(), roads.AsReadOnly(), landings.AsReadOnly(),
                new WorldRoute("Regional circuit", loopTiles.AsReadOnly(), loopLength, loopLength / profile.MovementSpeed), ratio);
        }
        throw new GameplayGenerationException($"No complete regional road loop fits: {missingJunctions} missing junction sets, " +
            $"{blockedArcs} blocked arcs, {invalidLoops} invalid cycles, {missingCoasts} missing coast approaches, {unbalanced} unbalanced approaches.");

        WorldRoute? Search(TilePosition from, TilePosition to, Func<TilePosition, bool>? allowed = null,
            IReadOnlySet<int>? excluded = null)
        {
            if (searchGrid is not null) return searchGrid.Find(from, to, workspace, allowed, excluded, cancellationToken);
            return allowed is null
                ? RoutePlanner.FindWithWorkspace(traversal, from, to, routeRadius, workspace, excluded,
                    CrossingPlanner.MaximumRiverSpan, cancellationToken)
                : RoutePlanner.FindConstrained(traversal, from, to, routeRadius, workspace, allowed, excluded,
                    CrossingPlanner.MaximumRiverSpan, cancellationToken);
        }

        Candidate Polar(TilePosition position)
        {
            double deltaX = (position.X - loopCenter.X) / axisX;
            double deltaY = (position.Y - loopCenter.Y) / axisY;
            return new(position, Math.Atan2(deltaY, deltaX), Math.Sqrt(deltaX * deltaX + deltaY * deltaY));
        }

        WorldRoadNode[] FindSourceNodes(DangerSourceLayout layout)
        {
            int primary = layout.Nearest(core.Center).Index;
            var result = new WorldRoadNode[layout.Sources.Count];
            result[primary] = primaryCore;
            var occupied = new HashSet<TilePosition> { core.Center };
            for (int source = 0; source < result.Length; source++)
            {
                if (source == primary) continue;
                float nearest = float.MaxValue;
                TilePosition? target = null;
                foreach (int index in CandidateGrid.Indices(terrain.Width, terrain.Height, 65536, cancellationToken))
                {
                    if (connectivity.Labels[index] != coreArea) continue;
                    var position = new TilePosition(index % terrain.Width, index / terrain.Width);
                    if (!naturalTraversal.CanOccupy(position.X, position.Y, routeRadius) || occupied.Contains(position)) continue;
                    if (layout.Nearest(position).Index != source) continue;
                    float distance = layout.DistanceSquared(position, source);
                    if (distance >= nearest) continue;
                    (target, nearest) = (position, distance);
                }
                if (target is not { } resolved)
                    throw new GameplayGenerationException($"Danger source {source + 1} has no reachable road destination.");
                occupied.Add(resolved);
                result[source] = new(2 * landingCount + 2 + source, $"Danger source {source + 1}", RoadNodeKind.Core, resolved);
            }
            return result;
        }

        float Distance(TilePosition first, TilePosition second) =>
            MathF.Sqrt(CrossingPlanner.SquaredDistance(first, second)) * tileSize;
    }

    internal static bool IsSimpleLoop(IReadOnlyList<TilePosition> tiles, TilePosition center)
    {
        if (tiles.Count < 4 || tiles[0] != tiles[^1]) return false;
        var visited = new HashSet<TilePosition>();
        var diagonals = new HashSet<(int X, int Y)>();
        double winding = 0;
        for (int index = 0; index < tiles.Count - 1; index++)
        {
            var current = tiles[index];
            var next = tiles[index + 1];
            if (!visited.Add(current) || current == center || current == next ||
                Math.Abs(current.X - next.X) > 1 || Math.Abs(current.Y - next.Y) > 1) return false;
            if (current.X != next.X && current.Y != next.Y && !diagonals.Add((current.X + next.X, current.Y + next.Y))) return false;
            double angle = Math.Atan2(next.Y - center.Y, next.X - center.X) - Math.Atan2(current.Y - center.Y, current.X - center.X);
            winding += Math.Atan2(Math.Sin(angle), Math.Cos(angle));
        }
        return Math.Abs(Math.Abs(winding) - Math.Tau) < 0.01;
    }

    private static double PositiveAngle(double angle) => (angle % Math.Tau + Math.Tau) % Math.Tau;
    private static double AngleDistance(double first, double second) => Math.Abs(Math.Atan2(Math.Sin(first - second), Math.Cos(first - second)));
}
