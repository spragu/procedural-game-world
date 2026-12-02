using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.World.Gameplay;

internal static partial class GameplayPlanner
{
    internal const int PassCount = 8;

    private static readonly GameplayPass<GameplayInput, CrossingLayout> Crossings =
        new("gameplay crossings", 1, 0x43524F5353494E47UL, PrepareCrossings);
    private static readonly GameplayPass<CrossingLayout, ProgressionLayout> Progression =
        new("gameplay progression", 2, 0x50524F4752455353UL, PlanProgression);
    private static readonly GameplayPass<ProgressionLayout, ConstructedLayout> Construction =
        new("gameplay construction", 1, 0x434F4E5354525543UL, ConstructTerrain);
    private static readonly GameplayPass<(ConstructedLayout Before, WorldMap Terrain), ConstructedLayout> CliffPasses =
        new("cliff terraces and passes", 1, 0x434C494646504153UL, AddCliffPasses);
    private static readonly GameplayPass<ConstructedLayout, ValidatedLayout> Regions =
        new("gameplay regions", 1, 0x524547494F4E5321UL, ValidateTerrain);
    private static readonly GameplayPass<ValidatedLayout, ValidatedLayout> Provinces =
        new("biome provinces", 1, 0x50524F56494E4345UL, ApplyProvinces);
    private static readonly GameplayPass<ValidatedLayout, ValidatedLayout> SignatureBiomes =
        new("signature biomes", 1, 0x53494742494F4D45UL, ApplySignatureBiomes);
    private static readonly GameplayPass<ValidatedLayout, PlannedActivities> SitesAndEncounters =
        new("gameplay sites and encounters", 1, SitePlanner.SeedSalt, PopulateSitesAndEncounters);
    private static readonly GameplayPass<(PlannedActivities Planned, IReadOnlyList<ScatterRule> Rules), ObstructedLayout> Obstacles =
        new("gameplay obstacles", 5, 0x4F42535441434C45UL, PlaceObstacles);
    private static readonly GameplayPass<ObstructedLayout, GameplayWorld> Finalize =
        new("gameplay final traversal", 1, 0x46494E414C495A45UL, FinalizeGameplay);
    private static readonly GameplayPass<(RegionMap Before, GameplayWorld World), GameplayWorld> ValidateObstacles =
        new("gameplay obstacle validation", 1, 0x56414C4944415445UL, ValidateObstaclePlacement);

    public static GameplayWorld Build(WorldMap terrain, WorldTile[] tiles, GameplayProfile profile,
        CancellationToken cancellationToken, Action<string, int, Action>? time = null, IReadOnlyList<ScatterRule>? obstacleRules = null,
        WorldMap? terracedTerrain = null, GameplayConstructionProfile? constructionProfile = null)
    {
        if (profile.ContentDensity is { } density)
        {
            double worldArea = (double)terrain.Scale.Width * terrain.Scale.Height;
            profile = profile with
            {
                RegionCount = GameplayContentDensity.Count(worldArea, density.AreaPerRegion, 1, GameplayProfile.MaximumRegionCount),
                CoastalLandingCount = GameplayContentDensity.Count(worldArea, density.AreaPerLanding, 4, 8),
            };
        }
        uint worldSeed = unchecked((uint)terrain.Options.Seed);
        var crossings = Run(Crossings, new GameplayInput(terrain, tiles, profile));
        var progression = Run(Progression, crossings);
        var construction = Run(Construction, progression);
        if (terracedTerrain is not null) construction = Run(CliffPasses, (construction, terracedTerrain));
        var regions = Run(Regions, construction);
        if (profile.UseBiomeProvinces) regions = Run(Provinces, regions);
        if (profile.ExtraObstacles.HasFlag(WorldObstacleLayers.SignatureBiomes)) regions = Run(SignatureBiomes, regions);
        var activities = Run(SitesAndEncounters, regions);
        var obstructed = Run(Obstacles, (activities, obstacleRules ?? ScatterCatalogue.For(profile.ExtraObstacles)));
        var final = Run(Finalize, obstructed);
        return Run(ValidateObstacles, (regions.Regions, final));

        TOutput Run<TInput, TOutput>(GameplayPass<TInput, TOutput> pass, TInput input)
        {
            var context = new GameplayPassContext(WorldSeedStreams.Stream(terrain.Options, pass.Name, worldSeed ^ pass.SeedSalt),
                cancellationToken, constructionProfile);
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

    private static ValidatedLayout ApplyProvinces(ValidatedLayout layout, GameplayPassContext context) =>
        layout with
        {
            Regions = BiomeProvincePlanner.Apply(layout.Regions, layout.Layout.Input.Tiles, layout.Reservations,
                context.Seed, context.CancellationToken),
        };

    private static ValidatedLayout ApplySignatureBiomes(ValidatedLayout layout, GameplayPassContext context)
    {
        SignatureBiomePlanner.Paint(layout.Regions, layout.Layout.Input.Tiles, layout.Reservations, context.Seed,
            context.CancellationToken);
        return layout;
    }

    private static CrossingLayout PrepareCrossings(GameplayInput input, GameplayPassContext context)
    {
        var (terrain, tiles, profile) = input;
        var cancellationToken = context.CancellationToken;
        var crossings = CrossingPlanner.Build(terrain, tiles, profile, cancellationToken);
        return new(input, crossings, TraversalPlanner.Build(terrain, profile, cancellationToken));
    }

    private static ConstructedLayout AddCliffPasses((ConstructedLayout Before, WorldMap Terrain) input, GameplayPassContext context)
    {
        var (before, terrain) = input;
        var layout = before.Layout;
        var (oldTerrain, tiles, profile) = layout.Input;
        var cancellation = context.CancellationToken;
        var traversal = TraversalPlanner.Build(oldTerrain, profile, cancellation);
        var protectedTiles = ObstacleProtection.Build(traversal, before.Reservations, [layout.Primary, layout.Alternate],
            before.RoadNetwork, layout.Landmarks, [], [], [], cancellation);
        TerraceTerrain.Apply(terrain, tiles, terrain.Options.Terraces!, cancellation, protectedTiles);
        CliffPassPlanner.OpenPasses(terrain, tiles, profile, cancellation, protectedTiles);
        return before with { Layout = layout with { Input = new GameplayInput(terrain, tiles, profile) } };
    }

    private static PlannedActivities PopulateSitesAndEncounters(ValidatedLayout validated, GameplayPassContext context)
    {
        var layout = validated.Layout;
        var cancellationToken = context.CancellationToken;
        var sites = SitePlanner.Build(validated.Regions, layout.Input.Tiles, validated.Reservations, layout.Entry, context.Seed,
            cancellationToken);
        var encounters = EncounterPlanner.Build(validated.Regions, validated.Reservations, layout.Landmarks, sites, cancellationToken);
        return new(validated, sites, encounters);
    }

    private static ObstructedLayout PlaceObstacles((PlannedActivities Planned, IReadOnlyList<ScatterRule> Rules) input,
        GameplayPassContext context)
    {
        var planned = input.Planned;
        var validated = planned.Layout;
        var candidates = ObstacleCandidatePlanner.Build(validated.Regions, validated.Reservations, input.Rules,
            context.Seed, context.CancellationToken);
        var scale = validated.Regions.Traversal.Scale;
        foreach (var site in planned.Sites)
            if (site.Template is { } template)
                candidates.AddRange(AuthoredTilePattern.Get(template.TemplateId).Cover(site.Center, site.Radius, scale, template));
        foreach (var landmark in validated.Layout.Landmarks)
            if (landmark.Template is { } template)
                candidates.AddRange(AuthoredTilePattern.GetArena(template.TemplateId).Cover(landmark.Center, landmark.Radius, scale, template));
        if (candidates.Count == 0) return new(planned, new([], []));
        var protectedTiles = ObstacleProtection.Build(validated.Regions, validated.Reservations, validated.Routes,
            validated.RoadNetwork, validated.Layout.Landmarks, planned.Sites, planned.Encounters, context.CancellationToken);
        ReadOnlyMemory<GameplayReservation> authoredKeepOut = candidates.Any(candidate => candidate.Authored)
            ? ObstacleProtection.Build(validated.Regions, validated.Reservations, validated.Routes, validated.RoadNetwork,
                validated.Layout.Landmarks.Where(landmark => landmark.Template is null).ToArray(), [], planned.Encounters,
                context.CancellationToken, protectSocketEdges: true) : default;
        var obstacles = ObstaclePlacement.Place(validated.Regions, protectedTiles, candidates, ObstacleSightAnchors(validated),
            context.CancellationToken, authoredKeepOut);
        return new(planned, obstacles);
    }

    private static GameplayWorld FinalizeGameplay(ObstructedLayout output, GameplayPassContext context)
    {
        var planned = output.Activities;
        var before = planned.Layout;
        var placement = output.Placement;
        var endgame = before.Layout.Landmarks[^1];
        if (endgame.Template is { } arenaTemplate)
        {
            var pattern = AuthoredTilePattern.GetArena(arenaTemplate.TemplateId);
            foreach (var required in pattern.Cover(endgame.Center, endgame.Radius, before.Regions.Traversal.Scale, arenaTemplate))
                if (!placement.Obstacles.Any(obstacle => obstacle.ArchetypeId == required.Archetype.Id &&
                    obstacle.WorldX == required.WorldX && obstacle.WorldY == required.WorldY && obstacle.RotationDegrees == required.RotationDegrees))
                    throw new GameplayGenerationException($"Arena template '{arenaTemplate.TemplateId}' failed cover placement validation.");
        }
        var validated = placement.Obstacles.Length == 0 ? before : ValidateTerrain(
            new(before.Layout, before.Reservations, before.RoadNetwork), context, placement.Collision, before.Regions);
        var layout = validated.Layout;
        var (terrain, _, profile) = layout.Input;
        var scale = profile.GetScale(terrain);
        var (entry, primary, arena, landmarks) = (layout.Entry, layout.Primary, layout.Arena, layout.Landmarks);
        var crossings = layout.Crossings;
        int placementAttempts = layout.PlacementAttempts;
        var (_, reservations, regions, roadNetwork, routes, minimumClearance, arenaClearance) = validated;
        var sites = planned.Sites;
        var encounters = planned.Encounters;
        int playableTiles = regions.Regions.Sum(region => region.TileCount);
        var quality = new GameplayQualityReport(regions.Connectivity.WalkableTiles, playableTiles,
            regions.Connectivity.Areas.Count - 1, regions.Regions.Count, crossings.Count,
            minimumClearance, arenaClearance, terrain[entry.X, entry.Y].Danger, placementAttempts,
            crossings.Count(crossing => crossing.IsRouteRepair), landmarks.Length, terrain[arena.X, arena.Y].Danger,
            CenterDistance(terrain, scale, arena), primary.Length, sites.Length,
            sites.Count(site => site.Kind == WorldSiteKind.PublicEvent), sites.Count(site => site.Kind == WorldSiteKind.DungeonEntrance),
            encounters.Length, encounters.Sum(encounter => encounter.SpawnPoints.Count),
            roadNetwork?.Landings.Count ?? 1, roadNetwork?.Roads.Count ?? 0,
            roadNetwork?.RegionalLoop.Length ?? 0f, roadNetwork?.ApproachTravelRatio ?? 1f)
        {
            CrossingSpacing = CrossingSpacingReport.Measure(terrain, scale.TileSize, context.CancellationToken),
        };
        return new GameplayWorld(regions, entry, landmarks[^1], routes, crossings, reservations, quality, landmarks, sites,
            encounters, roadNetwork, placement.Obstacles.Length == 0 ? null : placement.Collision, placement.Obstacles);
    }

    private static float RouteRadius(GameplayProfile profile) =>
        Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f;

    private static GameplayWorld ValidateObstaclePlacement((RegionMap Before, GameplayWorld World) input, GameplayPassContext context)
    {
        ObstacleValidation.Validate(input.Before, input.World, context.CancellationToken);
        return input.World;
    }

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
    private sealed record PlannedActivities(ValidatedLayout Layout, WorldSite[] Sites, WorldEncounter[] Encounters);
    private sealed record ObstructedLayout(PlannedActivities Activities, ObstaclePlacementResult Placement);
}
