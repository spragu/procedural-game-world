namespace ProceduralWorld.Core.World.Gameplay;

internal static class RoadNetworkConstruction
{
    public static WorldRoadNetwork Build(WorldMap terrain, WorldTile[] tiles, GameplayProfile profile,
        TilePosition entry, WorldLandmark core, int landingCount, RouteSearchWorkspace workspace, CancellationToken cancellationToken,
        GameplayReservation[]? reservations = null, GameplayConstructionProfile? timings = null)
    {
        TraversalMap natural, planning;
        using (timings?.Measure("road traversal preparation"))
        {
            natural = TraversalPlanner.BuildForFoundations(terrain, profile, cancellationToken);
            planning = TraversalPlanner.BuildForRoadConstruction(terrain, profile, cancellationToken);
        }
        WorldRoadNetwork network;
        using (timings?.Measure("road network planning"))
            network = RoadNetworkPlanner.Plan(planning, natural, entry, core, landingCount, workspace, CanPlaceLanding,
                cancellationToken, timings);
        using var construction = timings?.Measure("regional road painting and validation");
        float routeRadius = profile.MinimumRouteWidth / 2f + profile.PlayerRadius;
        if (profile.UseRoadHierarchy)
            network = network with { Roads = network.Roads.Select(road => ClassifyRoad(road, profile.MinimumRouteWidth)).ToArray() };
        foreach (var road in network.Roads)
        {
            float bridgeRadius = Math.Max(routeRadius, (road.Width ?? profile.MinimumRouteWidth) / 2f + profile.PlayerRadius);
            int radius = (int)MathF.Ceiling(bridgeRadius / natural.Scale.TileSize + 0.5f);
            foreach (var position in road.Route.Tiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int row = Math.Max(0, position.Y - radius); row <= Math.Min(terrain.Height - 1, position.Y + radius); row++)
                    for (int column = Math.Max(0, position.X - radius); column <= Math.Min(terrain.Width - 1, position.X + radius); column++)
                    {
                        int index = terrain.Index(column, row);
                        if (tiles[index].Biome == BiomeId.River)
                            tiles[index] = CrossingPlanner.Surface(tiles[index], BiomeId.RiverBridge);
                    }
            }
        }
        var finalTraversal = TraversalPlanner.Build(terrain, profile, cancellationToken);
        foreach (var road in profile.UseRoadHierarchy ? network.Roads.OrderBy(road => road.Surface) : network.Roads.AsEnumerable())
            for (int index = 1; index < road.Route.Tiles.Count; index++)
                if (!finalTraversal.CanStep(road.Route.Tiles[index - 1], road.Route.Tiles[index], routeRadius))
                    throw new GameplayGenerationException("Constructed regional road failed clearance validation.");
        if (reservations is null) return network;
        float endDanger = terrain[core.Center.X, core.Center.Y].Danger;
        var coreDanger = network.Nodes.Where(node => node.Kind == RoadNodeKind.Core)
            .ToDictionary(node => node.Id, node => terrain[node.Position.X, node.Position.Y].Danger);
        var junctionDanger = network.Nodes.Where(node => node.Kind == RoadNodeKind.RegionalJunction)
            .ToDictionary(node => node.Id, node => Math.Min(endDanger * 0.7f,
                Math.Clamp(terrain[node.Position.X, node.Position.Y].Danger, 0.25f, 0.5f) * terrain.Options.DifficultyStrength));
        foreach (var road in network.Roads)
        {
            float startDanger = road.Kind == RoadKind.CoastalApproach
                ? Math.Min(profile.MaximumStarterDanger, junctionDanger[road.ToNodeId]) : junctionDanger[road.FromNodeId];
            float destinationDanger = road.Kind == RoadKind.InwardApproach ? coreDanger[road.ToNodeId] : junctionDanger[road.ToNodeId];
            float distance = 0f;
            for (int pathIndex = 0; pathIndex < road.Route.Tiles.Count; pathIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var position = road.Route.Tiles[pathIndex];
                if (pathIndex > 0)
                    distance += MathF.Sqrt(CrossingPlanner.SquaredDistance(position, road.Route.Tiles[pathIndex - 1])) * natural.Scale.TileSize;
                float danger = ProgressionPlanner.DangerAt(distance / Math.Max(road.Route.Length, natural.Scale.TileSize), startDanger, destinationDanger);
                Paint(position, (road.Width ?? profile.MinimumRouteWidth) / 2f, index =>
                {
                    var protectedSurface = GameplayReservation.Arena | GameplayReservation.Starter |
                        GameplayReservation.PrimaryRoute | GameplayReservation.AlternateRoute;
                    if (!Biomes.Get(tiles[index].Biome).IsPassable) return;
                    reservations[index] |= GameplayReservation.NetworkRoad;
                    if ((reservations[index] & protectedSurface) != 0) return;
                    var biome = terrain.Options.UseFordsAndWaterfalls && tiles[index].Biome == BiomeId.Stream
                        ? BiomeId.Stream : RoadBiome(road.Surface, tiles[index].Biome);
                    tiles[index] = CrossingPlanner.Surface(tiles[index], biome, danger: danger);
                });
            }
        }
        foreach (var landing in network.Landings)
            Paint(landing.Center, landing.SafeRadius, index =>
            {
                if (!Biomes.Get(tiles[index].Biome).IsPassable || (reservations[index] & GameplayReservation.Arena) != 0)
                    throw new GameplayGenerationException("A coastal landing overlaps blocked terrain or a progression landmark.");
                reservations[index] |= (GameplayReservation.Starter | GameplayReservation.NoSpawn);
                tiles[index] = CrossingPlanner.Surface(tiles[index], tiles[index].Biome,
                    danger: Math.Min(tiles[index].Danger, MathF.Floor(profile.MaximumStarterDanger * 255f) / 255f));
            });
        return network;

        bool CanPlaceLanding(TilePosition position)
        {
            float safeRadius = profile.MinimumRouteWidth * 2f;
            if (!natural.CanOccupy(position.X, position.Y, safeRadius + profile.PlayerRadius)) return false;
            if (reservations is null) return true;
            bool clear = true;
            Paint(position, safeRadius + profile.PlayerRadius, index =>
            {
                if ((reservations[index] & GameplayReservation.Arena) != 0) clear = false;
            });
            return clear;
        }

        void Paint(TilePosition center, float radiusInUnits, Action<int> paint)
        {
            int extent = (int)MathF.Ceiling(radiusInUnits / natural.Scale.TileSize);
            for (int row = Math.Max(0, center.Y - extent); row <= Math.Min(terrain.Height - 1, center.Y + extent); row++)
                for (int column = Math.Max(0, center.X - extent); column <= Math.Min(terrain.Width - 1, center.X + extent); column++)
                    if (CrossingPlanner.SquaredDistance(center, new(column, row)) * natural.Scale.TileSize * natural.Scale.TileSize <= radiusInUnits * radiusInUnits)
                        paint(terrain.Index(column, row));
        }
    }

    internal static WorldRoad ClassifyRoad(WorldRoad road, float standardWidth) => road.Kind switch
    {
        RoadKind.CoastalApproach => road with { Surface = RoadSurface.Causeway, Width = standardWidth * 1.5f },
        RoadKind.RegionalLoop => road with { Surface = RoadSurface.Track, Width = standardWidth },
        _ => road with { Surface = RoadSurface.HiddenPath, Width = standardWidth * .65f },
    };

    internal static BiomeId RoadBiome(RoadSurface? surface, BiomeId current)
    {
        if (current == BiomeId.RiverBridge || surface == RoadSurface.HiddenPath ||
            surface is not null && Biomes.Get(current).IsWater)
            return current;
        return surface == RoadSurface.Track ? BiomeId.RockyShore : BiomeId.AncientRoad;
    }
}
