using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.World.Gameplay;

internal static partial class GameplayPlanner
{
    private static ConstructedLayout ConstructTerrain(ProgressionLayout layout, GameplayPassContext context)
    {
        var (terrain, tiles, profile) = layout.Input;
        var scale = profile.GetScale(terrain);
        var cancellationToken = context.CancellationToken;
        var (entry, primary, alternate, landmarks) = (layout.Entry, layout.Primary, layout.Alternate, layout.Landmarks);
        var crossings = layout.Crossings;
        var searchWorkspace = layout.SearchWorkspace;
        var reservations = new GameplayReservation[terrain.TileCount];
        float startDanger = Math.Min(terrain[entry.X, entry.Y].Danger, profile.MaximumStarterDanger);
        float endgameDanger = landmarks[^1].TargetDanger;
        using (context.ConstructionProfile?.Measure("arena surfaces"))
        {
            foreach (var landmark in landmarks)
            {
                float floor = terrain[landmark.Center.X, landmark.Center.Y].Elevation;
                PaintDisk(landmark.Center, landmark.Radius, (index, position) =>
                {
                    var surface = LandmarkTemplate.SurfaceAt(landmark,
                        (position.X - landmark.Center.X) * scale.TileSize, (position.Y - landmark.Center.Y) * scale.TileSize, scale.TileSize);
                    tiles[index] = CrossingPlanner.Surface(tiles[index], surface ?? tiles[index].Biome,
                        elevation: surface.HasValue ? floor : tiles[index].Elevation, danger: landmark.TargetDanger);
                    reservations[index] |= GameplayReservation.Arena;
                });
            }
        }

        using (context.ConstructionProfile?.Measure("primary and alternate roads"))
        {
            BuildRoad(primary, GameplayReservation.PrimaryRoute);
            BuildRoad(alternate, GameplayReservation.AlternateRoute);
        }
        PaintDisk(entry, profile.MinimumRouteWidth * 2f, (index, _) =>
        {
            reservations[index] |= (GameplayReservation.Starter | GameplayReservation.NoSpawn);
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
                        reservations[terrain.Index(column, row)] |= (GameplayReservation.Crossing | GameplayReservation.NoSpawn);
            }
        }
        foreach (var landmark in landmarks)
            foreach (var entrance in landmark.Entrances)
                PaintDisk(entrance, profile.ArenaExitWidth / 2f, (index, _) => reservations[index] |= GameplayReservation.NoSpawn);

        WorldRoadNetwork? roadNetwork = null;
        if (profile.CoastalLandingCount > 0)
            roadNetwork = RoadNetworkConstruction.Build(terrain, tiles, profile, entry, landmarks[^1],
                profile.CoastalLandingCount, searchWorkspace, cancellationToken, reservations, context.ConstructionProfile);
        if (terrain.Options.UseFordsAndWaterfalls)
            CrossingPlanner.AddFords(terrain, [primary, alternate, .. roadNetwork?.Roads.Select(road => road.Route) ?? []],
                profile.MinimumRouteWidth, crossings, reservations, cancellationToken);
        if (profile.ArenaCoverTemplate is { } templateId)
            using (context.ConstructionProfile?.Measure("authored arena placement"))
                layout = layout with { Landmarks = PlaceArenaTemplate(templateId) };
        using (context.ConstructionProfile?.Measure("slope refresh")) RefreshSlopes();

        return new(layout, reservations, roadNetwork);

        WorldLandmark[] PlaceArenaTemplate(string id)
        {
            var pattern = AuthoredTilePattern.GetArena(id);
            var landmark = landmarks[^1];
            var traversal = TraversalPlanner.Build(terrain, profile, cancellationToken);
            var keepOut = ObstacleProtection.Build(traversal, reservations, [primary, alternate], roadNetwork,
                landmarks[..^1], [], [], [], cancellationToken);
            var footprint = new List<int>();
            int socketReach = (int)MathF.Floor(profile.PlayerRadius / scale.TileSize + .5f);
            int startingVariant = (int)(context.Seed & 7);
            int obstructedEntrances = 0;
            int obstructedSockets = 0;
            int obstructedWalls = 0;
            for (int offset = 0; offset < 8; offset++)
            {
                var placement = pattern.Place(landmark.Center, landmark.Radius, scale.TileSize, (uint)((startingVariant + offset) & 7));
                if (!placement.Entrances.All(position => traversal.CanOccupy(position.X, position.Y, profile.ArenaExitWidth / 2f)))
                { obstructedEntrances++; continue; }
                if (!placement.SpawnSockets.All(position => traversal.CanOccupy(position.X, position.Y) &&
                        (reservations[terrain.Index(position.X, position.Y)] & GameplayReservation.NoSpawn) == 0))
                { obstructedSockets++; continue; }
                if (!pattern.Cover(landmark.Center, landmark.Radius, scale, placement).All(cover => Fits(cover, placement.SpawnSockets)))
                { obstructedWalls++; continue; }
                PaintDisk(landmark.Center, landmark.Radius, (index, position) =>
                {
                    var surface = pattern.SurfaceAt((position.X - landmark.Center.X) * scale.TileSize,
                        (position.Y - landmark.Center.Y) * scale.TileSize, landmark.Radius, placement);
                    if (surface is { } biome) tiles[index] = CrossingPlanner.Surface(tiles[index], biome);
                });
                foreach (var entrance in placement.Entrances)
                    PaintDisk(entrance, profile.ArenaExitWidth / 2f, (index, _) => reservations[index] |= GameplayReservation.NoSpawn);
                return [.. landmarks[..^1], landmark with { Template = placement }];
            }
            throw new GameplayGenerationException($"Arena template '{id}' does not fit: {obstructedEntrances} orientations with obstructed entrances, " +
                $"{obstructedSockets} obstructed sockets, {obstructedWalls} obstructed walls.");

            bool Fits(ObstacleCandidate cover, IReadOnlyList<TilePosition> sockets) => ObstacleFootprintRaster.Rasterize(cover, terrain, scale, footprint) &&
                footprint.All(index => (keepOut[index] & (GameplayReservation.ObstacleKeepOut | GameplayReservation.NoSpawn)) == 0 &&
                    sockets.All(socket => Math.Max(Math.Abs(socket.X - index % terrain.Width),
                        Math.Abs(socket.Y - index / terrain.Width)) > socketReach));
        }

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
                        reservations[index] |= GameplayReservation.NoSpawn;
                });
                PaintDisk(position, profile.MinimumRouteWidth / 2f, (index, _) =>
                {
                    reservations[index] |= reservation;
                    var tile = tiles[index];
                    if ((reservations[index] & GameplayReservation.Arena) != 0 || !Biomes.Get(tile.Biome).IsPassable) return;
                var surface = tile.Biome == BiomeId.RiverBridge || terrain.Options.UseFordsAndWaterfalls && tile.Biome == BiomeId.Stream
                    ? tile.Biome : BiomeId.AncientRoad;
                tiles[index] = CrossingPlanner.Surface(tile, surface, danger: danger);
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
                        reservations[index] |= (GameplayReservation.Crossing | GameplayReservation.NoSpawn);
                    tiles[index] = CrossingPlanner.Surface(tiles[index], tiles[index].Biome, slope: MathF.Sqrt(deltaX * deltaX + deltaY * deltaY));
                }
            }
        }
    }

    private static ValidatedLayout ValidateTerrain(ConstructedLayout construction, GameplayPassContext context) =>
        ValidateTerrain(construction, context, default, null);

    private static ValidatedLayout ValidateTerrain(ConstructedLayout construction, GameplayPassContext context,
        ReadOnlyMemory<WorldTileCollision> collision, RegionMap? previousRegions)
    {
        var layout = construction.Layout;
        var (terrain, _, profile) = layout.Input;
        var (entry, primary, alternate, arena, entrances, landmarks) =
            (layout.Entry, layout.Primary, layout.Alternate, layout.Arena, layout.Entrances, layout.Landmarks);
        var roadNetwork = construction.RoadNetwork;
        var cancellationToken = context.CancellationToken;
        float routeRadius = RouteRadius(profile);
        var traversal = TraversalPlanner.BuildWithObstacles(terrain, profile, collision, cancellationToken);
        var regions = previousRegions is null ? RegionPlanner.Build(traversal, entry, cancellationToken)
            : RegionPlanner.RebuildAfterObstacles(previousRegions, traversal, entry, cancellationToken);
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
        float requiredArenaClearance = landmarks[^1].Template is not null && !collision.IsEmpty
            ? routeRadius : profile.ArenaRadius + profile.PlayerRadius;
        if (arenaClearance < requiredArenaClearance || regions.RegionAt(arena.X, arena.Y) == 0)
            throw new GameplayGenerationException("Constructed arena failed final reachability or clearance validation.");
        foreach (var entrance in entrances.Concat(landmarks[^1].Template?.Entrances ?? []))
            if (!traversal.CanOccupy(entrance.X, entrance.Y, profile.ArenaExitWidth / 2f))
                throw new GameplayGenerationException("Constructed arena failed exit-width validation.");
        foreach (var landmark in landmarks)
        {
            float clearRadius = landmark.Template is not null && !collision.IsEmpty ? routeRadius : landmark.Radius + profile.PlayerRadius;
            if (regions.RegionAt(landmark.Center.X, landmark.Center.Y) == 0 ||
                !traversal.CanOccupy(landmark.Center.X, landmark.Center.Y, clearRadius))
                throw new GameplayGenerationException("A progression landmark failed final clearance or reachability validation.");
            foreach (var entrance in landmark.Entrances)
                if (!traversal.CanOccupy(entrance.X, entrance.Y, profile.ArenaExitWidth / 2f))
                    throw new GameplayGenerationException("A progression landmark failed final entrance validation.");
        }

        return new(layout, construction.Reservations, regions, roadNetwork, routes, minimumClearance, arenaClearance);
    }
}
