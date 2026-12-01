namespace ProceduralWorld.Core.World.Gameplay;

internal static partial class GameplayPlanner
{
    internal const int PassCount = 5;

    private static readonly GameplayPass<GameplayInput, CrossingLayout> Crossings =
        new("gameplay crossings", 1, 0x43524F5353494E47UL, PrepareCrossings);
    private static readonly GameplayPass<CrossingLayout, ProgressionLayout> Progression =
        new("gameplay progression", 1, 0x50524F4752455353UL, PlanProgression);
    private static readonly GameplayPass<ProgressionLayout, ConstructedLayout> Construction =
        new("gameplay construction", 1, 0x434F4E5354525543UL, ConstructTerrain);
    private static readonly GameplayPass<ConstructedLayout, ValidatedLayout> Regions =
        new("gameplay regions", 1, 0x524547494F4E5321UL, ValidateTerrain);
    private static readonly GameplayPass<ValidatedLayout, GameplayWorld> SitesAndEncounters =
        new("gameplay sites and encounters", 1, SitePlanner.SeedSalt, PopulateSitesAndEncounters);

    public static GameplayWorld Build(WorldMap terrain, WorldTile[] tiles, GameplayProfile profile,
        CancellationToken cancellationToken, Action<string, int, Action>? time = null)
    {
        uint worldSeed = unchecked((uint)terrain.Options.Seed);
        var crossings = Run(Crossings, new GameplayInput(terrain, tiles, profile));
        var progression = Run(Progression, crossings);
        var construction = Run(Construction, progression);
        var regions = Run(Regions, construction);
        return Run(SitesAndEncounters, regions);

        TOutput Run<TInput, TOutput>(GameplayPass<TInput, TOutput> pass, TInput input)
        {
            var context = new GameplayPassContext(worldSeed ^ pass.SeedSalt, cancellationToken);
            if (time is null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return pass.Execute(input, context);
            }

            TOutput result = default!;
            time(pass.Name, pass.Version, () => result = pass.Execute(input, context));
            return result;
        }
    }

    private static CrossingLayout PrepareCrossings(GameplayInput input, GameplayPassContext context)
    {
        var (terrain, tiles, profile) = input;
        var cancellationToken = context.CancellationToken;
        var crossings = CrossingPlanner.Build(terrain, tiles, profile, cancellationToken);
        return new(input, crossings, TraversalPlanner.Build(terrain, profile, cancellationToken));
    }

    private static GameplayWorld PopulateSitesAndEncounters(ValidatedLayout validated, GameplayPassContext context)
    {
        var layout = validated.Layout;
        var (terrain, tiles, profile) = layout.Input;
        var scale = profile.GetScale(terrain);
        var (entry, primary, arena, landmarks) = (layout.Entry, layout.Primary, layout.Arena, layout.Landmarks);
        var crossings = layout.Crossings;
        int placementAttempts = layout.PlacementAttempts;
        var (_, reservations, regions, roadNetwork, routes, minimumClearance, arenaClearance) = validated;
        var cancellationToken = context.CancellationToken;
        var sites = SitePlanner.Build(regions, tiles, reservations, entry, context.Seed, cancellationToken);
        var encounters = EncounterPlanner.Build(regions, reservations, landmarks, sites, cancellationToken);
        int playableTiles = regions.Regions.Sum(region => region.TileCount);
        var quality = new GameplayQualityReport(regions.Connectivity.WalkableTiles, playableTiles,
            regions.Connectivity.Areas.Count - 1, regions.Regions.Count, crossings.Count,
            minimumClearance, arenaClearance, terrain[entry.X, entry.Y].Danger, placementAttempts,
            crossings.Count(crossing => crossing.IsRouteRepair), landmarks.Length, terrain[arena.X, arena.Y].Danger,
            CenterDistance(terrain, scale, arena), primary.Length, sites.Length,
            sites.Count(site => site.Kind == WorldSiteKind.PublicEvent), sites.Count(site => site.Kind == WorldSiteKind.DungeonEntrance),
            encounters.Length, encounters.Sum(encounter => encounter.SpawnPoints.Count),
            roadNetwork?.Landings.Count ?? 1, roadNetwork?.Roads.Count ?? 0,
            roadNetwork?.RegionalLoop.Length ?? 0f, roadNetwork?.ApproachTravelRatio ?? 1f);
        return new GameplayWorld(regions, entry, landmarks[^1], routes, crossings, reservations, quality, landmarks, sites, encounters, roadNetwork);
    }

    private static float RouteRadius(GameplayProfile profile) =>
        Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f;

    private static float CenterDistance(WorldMap terrain, WorldScale scale, TilePosition position)
    {
        float centerX = (position.X + 0.5f - terrain.Width * 0.5f) * scale.TileSize;
        float centerY = (position.Y + 0.5f - terrain.Height * 0.5f) * scale.TileSize;
        return MathF.Sqrt(centerX * centerX + centerY * centerY);
    }

    private sealed record GameplayInput(WorldMap Terrain, WorldTile[] Tiles, GameplayProfile Profile);
    private sealed record CrossingLayout(GameplayInput Input, List<WorldCrossing> Crossings, TraversalMap Traversal);
    private sealed record ProgressionLayout(GameplayInput Input, List<WorldCrossing> Crossings,
        RouteSearchWorkspace SearchWorkspace, TilePosition Entry, WorldRoute Primary, WorldRoute Alternate,
        TilePosition Arena, TilePosition[] Entrances, WorldLandmark[] Landmarks, int PlacementAttempts);
    private sealed record ConstructedLayout(ProgressionLayout Layout, GameplayReservation[] Reservations, WorldRoadNetwork? RoadNetwork);
    private sealed record ValidatedLayout(ProgressionLayout Layout, GameplayReservation[] Reservations, RegionMap Regions,
        WorldRoadNetwork? RoadNetwork, WorldRoute[] Routes, float MinimumClearance, float ArenaClearance);
}
