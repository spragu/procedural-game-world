namespace ProceduralWorld.Core.World.Gameplay;

internal static partial class GameplayPlanner
{
    private static TilePosition[] ObstacleSightAnchors(ValidatedLayout layout)
    {
        var landings = layout.RoadNetwork?.Landings.Select(landing => landing.Center) ?? [layout.Layout.Entry];
        return landings.Concat(layout.Layout.Landmarks.SelectMany(landmark => landmark.Entrances)).Distinct().ToArray();
    }

    private static GameplayReservation[] ProtectObstacleClearance(PlannedActivities planned, CancellationToken cancellationToken)
    {
        var validated = planned.Layout;
        var layout = validated.Layout;
        var (terrain, _, profile) = layout.Input;
        float tileSize = validated.Regions.Traversal.Scale.TileSize;
        var protectedTiles = validated.Reservations.ToArray();
        foreach (var route in validated.Routes)
            ProtectRoute(route, RouteRadius(profile));
        if (validated.RoadNetwork is { } network)
        {
            foreach (var road in network.Roads)
                ProtectRoute(road.Route, profile.MinimumRouteWidth / 2f + profile.PlayerRadius);
            foreach (var landing in network.Landings)
                Protect(landing.Center, landing.SafeRadius + profile.PlayerRadius);
        }
        foreach (var landmark in layout.Landmarks)
        {
            Protect(landmark.Center, landmark.Radius + profile.PlayerRadius);
            foreach (var entrance in landmark.Entrances) Protect(entrance, profile.ArenaExitWidth / 2f);
        }
        foreach (var site in planned.Sites)
        {
            Protect(site.Center, site.Radius + 3f * profile.PlayerRadius);
            Protect(site.Arrival, profile.PlayerRadius);
            Protect(site.Retreat, profile.PlayerRadius);
        }
        foreach (var encounter in planned.Encounters)
            foreach (var spawn in encounter.SpawnPoints)
                Protect(spawn, encounter.ActorRadius);
        foreach (var region in validated.Regions.Regions)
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

        void Protect(TilePosition center, float radius)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Match the square clearance units used by traversal and route validation.
            int reach = (int)MathF.Ceiling(radius / tileSize + 0.5f) - 1;
            for (int y = Math.Max(0, center.Y - reach); y <= Math.Min(terrain.Height - 1, center.Y + reach); y++)
                for (int x = Math.Max(0, center.X - reach); x <= Math.Min(terrain.Width - 1, center.X + reach); x++)
                    protectedTiles[terrain.Index(x, y)] |= GameplayReservation.ObstacleKeepOut;
        }
    }
}
