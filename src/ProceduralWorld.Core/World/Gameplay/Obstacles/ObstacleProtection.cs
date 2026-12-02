namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class ObstacleProtection
{
    internal static GameplayReservation[] Build(RegionMap regions, ReadOnlySpan<GameplayReservation> reservations,
        IReadOnlyList<WorldRoute> routes, WorldRoadNetwork? network, IReadOnlyList<WorldLandmark> landmarks,
        IReadOnlyList<WorldSite> sites, IReadOnlyList<WorldEncounter> encounters, CancellationToken cancellationToken,
        bool protectSocketEdges = false)
        => Build(regions.Traversal, reservations, routes, network, landmarks, sites, encounters, regions.Regions,
            cancellationToken, protectSocketEdges);

    internal static GameplayReservation[] Build(TraversalMap traversal, ReadOnlySpan<GameplayReservation> reservations,
        IReadOnlyList<WorldRoute> routes, WorldRoadNetwork? network, IReadOnlyList<WorldLandmark> landmarks,
        IReadOnlyList<WorldSite> sites, IReadOnlyList<WorldEncounter> encounters, IReadOnlyList<WorldRegion> regions,
        CancellationToken cancellationToken, bool protectSocketEdges = false)
    {
        var terrain = traversal.Terrain;
        var profile = traversal.Profile;
        float tileSize = traversal.Scale.TileSize;
        var protectedTiles = reservations.ToArray();
        foreach (var route in routes)
            ProtectRoute(route, Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f);
        if (network is not null)
        {
            foreach (var road in network.Roads)
                ProtectRoute(road.Route, profile.MinimumRouteWidth / 2f + profile.PlayerRadius);
            foreach (var landing in network.Landings)
                Protect(landing.Center, landing.SafeRadius + profile.PlayerRadius);
        }
        foreach (var landmark in landmarks)
        {
            Protect(landmark.Center, landmark.Radius + profile.PlayerRadius);
            foreach (var entrance in landmark.Entrances) Protect(entrance, profile.ArenaExitWidth / 2f);
        }
        foreach (var site in sites)
        {
            Protect(site.Center, site.Radius + 3f * profile.PlayerRadius);
            Protect(site.Arrival, profile.PlayerRadius);
            Protect(site.Retreat, profile.PlayerRadius);
        }
        foreach (var encounter in encounters)
            foreach (var spawn in encounter.SpawnPoints)
                Protect(spawn, encounter.ActorRadius, protectSocketEdges);
        foreach (var region in regions)
            Protect(region.Anchor, profile.PlayerRadius);
        return protectedTiles;

        void ProtectRoute(WorldRoute route, float radius)
        {
            for (int index = 0; index < route.Tiles.Count; index++)
            {
                var position = route.Tiles[index];
                Protect(position, radius);
                if (index == 0) continue;
                var previous = route.Tiles[index - 1];
                if (previous.X == position.X || previous.Y == position.Y) continue;
                Protect(new(previous.X, position.Y), radius);
                Protect(new(position.X, previous.Y), radius);
            }
        }

        void Protect(TilePosition center, float radius, bool includeTouchingTiles = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Match the square clearance units used by traversal and route validation.
            float extent = radius / tileSize + 0.5f;
            int reach = includeTouchingTiles ? (int)MathF.Floor(extent) : (int)MathF.Ceiling(extent) - 1;
            for (int y = Math.Max(0, center.Y - reach); y <= Math.Min(terrain.Height - 1, center.Y + reach); y++)
                for (int x = Math.Max(0, center.X - reach); x <= Math.Min(terrain.Width - 1, center.X + reach); x++)
                    protectedTiles[terrain.Index(x, y)] |= GameplayReservation.ObstacleKeepOut;
        }
    }
}
