namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class ObstacleValidation
{
    internal static void Validate(RegionMap before, GameplayWorld world, CancellationToken cancellationToken)
    {
        ValidateReachability(before, world.Regions.Connectivity, world.Traversal, world.Entry, cancellationToken);
        ValidatePlacement(world, cancellationToken);
    }

    internal static void ValidateReachability(RegionMap before, ConnectivityMap connectivity, TraversalMap after,
        TilePosition entry, CancellationToken cancellationToken)
    {
        var profile = after.Profile;
        if (!ReferenceEquals(before.Traversal, after))
        {
            ValidateReachability(before.Connectivity, connectivity, after, entry, profile.PlayerRadius, cancellationToken);
            float oneStep = after.Scale.TileSize * 0.5f;
            ReadOnlySpan<float> validationRadii = [0.35f, 1f];
            foreach (float radius in validationRadii)
            {
                if (radius == profile.PlayerRadius || radius <= oneStep && profile.PlayerRadius <= oneStep) continue;
                var initial = ConnectivityMap.Build(before.Traversal, radius, cancellationToken);
                var final = ConnectivityMap.Build(after, radius, cancellationToken);
                ValidateReachability(initial, final, after, entry, radius, cancellationToken);
            }
        }
    }

    internal static void ValidatePlacement(GameplayWorld world, CancellationToken cancellationToken)
    {
        var after = world.Traversal;
        var profile = after.Profile;
        foreach (var route in world.Routes)
            ValidateRoad(after, route, Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f, cancellationToken);
        if (world.RoadNetwork is { } network)
            foreach (var road in network.Roads)
                ValidateRoad(after, road.Route, profile.MinimumRouteWidth / 2f + profile.PlayerRadius, cancellationToken);

        foreach (var landing in world.Landings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!world.CanPlayerSpawnAt(landing.Center.X, landing.Center.Y))
                throw new GameplayGenerationException($"Obstacles blocked landing '{landing.Name}'.");
        }
        foreach (var encounter in world.Encounters)
            foreach (var spawn in encounter.SpawnPoints)
                if (!SitePlacement.CanSpawn(world.Regions, world.Reservations, spawn, encounter.ActorRadius, cancellationToken))
                    throw new GameplayGenerationException($"Obstacles blocked a spawn in encounter '{encounter.Id}' at ({spawn.X}, {spawn.Y}).");
    }

    internal static void ValidateReachability(ConnectivityMap before, ConnectivityMap after, TraversalMap traversal,
        TilePosition entry, float radius, CancellationToken cancellationToken)
    {
        int beforeEntry = before.AreaAt(entry.X, entry.Y);
        if (beforeEntry == 0) return;
        int afterEntry = after.AreaAt(entry.X, entry.Y);
        var beforeLabels = before.Labels;
        var afterLabels = after.Labels;
        int width = traversal.Terrain.Width;
        for (int index = 0; index < beforeLabels.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (beforeLabels[index] != beforeEntry || afterLabels[index] == 0 || afterLabels[index] == afterEntry) continue;
            throw new GameplayGenerationException($"Obstacles cut off tile ({index % width}, {index / width}) for actor radius {radius}.");
        }
    }

    private static void ValidateRoad(TraversalMap traversal, WorldRoute route, float radius, CancellationToken cancellationToken)
    {
        for (int index = 0; index < route.Tiles.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tile = route.Tiles[index];
            bool remainsClear = index == 0 ? traversal.CanOccupy(tile.X, tile.Y, radius)
                : traversal.CanStep(route.Tiles[index - 1], tile, radius);
            if (!remainsClear)
                throw new GameplayGenerationException($"Obstacles narrowed road '{route.Name}' at ({tile.X}, {tile.Y}).");
        }
    }
}
