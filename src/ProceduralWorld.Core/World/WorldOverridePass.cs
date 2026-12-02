using System.Diagnostics;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.World;

internal static class WorldOverridePass
{
    internal static WorldGenerationResult Apply(WorldGenerationResult result, WorldOverrideLayer layer, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var before = result.Gameplay ?? throw new InvalidDataException("Authored overrides require gameplay.");
        var original = result.Map;
        var tiles = original.Tiles.ToArray();
        var terrain = new WorldMap(original.Options, tiles, original.GeneratorVersion, original.FingerprintFormatVersion,
            original.GameplayLayoutVersion, original.Scale);
        var reservations = before.Reservations.ToArray();
        foreach (var patch in layer.PaintBiome)
        {
            if (!Enum.IsDefined(patch.Biome) || BiomeCatalogue.IsSignature(patch.Biome) &&
                !before.Profile.ExtraObstacles.HasFlag(WorldObstacleLayers.SignatureBiomes))
                throw new InvalidDataException("A biome override must use a catalogue biome.");
            foreach (int index in TilesIn(patch.Bounds, terrain, token))
                tiles[index] = tiles[index].WithBiome(patch.Biome);
        }
        foreach (var bounds in layer.NoBuild)
            foreach (int index in TilesIn(bounds, terrain, token))
                reservations[index] |= GameplayReservation.NoBuild;

        var obstacles = ApplyObstacles(terrain, before, reservations, layer, token, out var collision);
        var traversal = TraversalPlanner.BuildWithObstacles(terrain, before.Profile, collision, token);
        var connectivity = ConnectivityMap.Build(traversal, before.Profile.PlayerRadius, token);
        ObstacleValidation.ValidateReachability(before.Regions, connectivity, traversal, before.Entry, token);
        var regions = RegionPlanner.Project(traversal, connectivity, before.Entry, before.Regions.Labels.ToArray(),
            before.Regions.Regions, token);
        var sites = before.Sites.ToList();
        foreach (var pin in layer.PinSites)
        {
            var center = new TilePosition(pin.X, pin.Y);
            if (string.IsNullOrWhiteSpace(pin.Name) || pin.Name.Length > 120 || !Enum.IsDefined(pin.Kind) ||
                !float.IsFinite(pin.Radius) || pin.Radius < terrain.Scale.TileSize ||
                pin.Radius > Math.Min(terrain.Scale.Width, terrain.Scale.Height) ||
                !terrain.InBounds(center.X, center.Y) ||
                !SitePlacement.CanPlace(regions, reservations, center, pin.Radius + before.Profile.PlayerRadius * 2, token))
                throw new GameplayGenerationException($"Pinned site '{pin.Name}' has no clear playable footprint at ({pin.X}, {pin.Y}).");

            ushort regionId = regions.RegionAt(pin.X, pin.Y);
            var theme = regions.Regions[regionId - 1].Theme;
            var recipe = SiteCatalog.Get(theme, pin.Kind);
            float danger = terrain[pin.X, pin.Y].Danger;
            if (danger < recipe.MinimumDanger)
                throw new GameplayGenerationException($"Pinned site '{pin.Name}' has insufficient danger for {pin.Kind}.");
            int id = checked(sites.Select(site => site.Id).DefaultIfEmpty().Max() + 1);
            var arrival = pin.Kind == WorldSiteKind.PublicEvent
                ? new TilePosition(pin.X + Math.Max(1, (int)((pin.Radius - before.Profile.PlayerRadius * 2) / terrain.Scale.TileSize)), pin.Y)
                : center;
            var site = new WorldSite(id, recipe.Id, pin.Name, pin.Kind, theme, regionId, center, pin.Radius, arrival, danger);
            SitePlanner.Paint(regions, tiles, reservations, [site], token);
            sites.Add(site);
        }

        var encounters = before.Encounters.ToList();
        if (layer.PinSites.Length != 0)
        {
            var pinned = sites.Skip(before.Sites.Count).ToArray();
            var authoredEncounters = EncounterPlanner.Build(regions, reservations, [], pinned, token);
            if (pinned.Count(site => site.Kind == WorldSiteKind.PublicEvent) != authoredEncounters.Length)
                throw new GameplayGenerationException("A pinned public event has no valid encounter spawn.");
            encounters.AddRange(authoredEncounters);
        }

        var quality = before.Quality with
        {
            WalkableTiles = regions.Connectivity.WalkableTiles,
            PlayableTiles = regions.Regions.Sum(region => region.TileCount),
            DisconnectedAreas = regions.Connectivity.Areas.Count - 1,
            RegionCount = regions.Regions.Count,
            MinimumRouteClearance = before.Routes.SelectMany(route => route.Tiles)
                .Select(tile => traversal.ClearanceAt(tile.X, tile.Y)).DefaultIfEmpty().Min(),
            ArenaClearance = traversal.ClearanceAt(before.Landmark.Center.X, before.Landmark.Center.Y),
            OptionalSites = sites.Count,
            PublicEventSites = sites.Count(site => site.Kind == WorldSiteKind.PublicEvent),
            DungeonEntrances = sites.Count(site => site.Kind == WorldSiteKind.DungeonEntrance),
            EncounterLocations = encounters.Count,
            SpawnPoints = encounters.Sum(encounter => encounter.SpawnPoints.Count),
            CrossingSpacing = CrossingSpacingReport.Measure(terrain, terrain.Scale.TileSize, token),
        };
        var gameplay = new GameplayWorld(regions, before.Entry, before.Landmark, before.Routes.ToArray(),
            before.Crossings.ToList(), reservations, quality, before.Landmarks.ToArray(), sites.ToArray(), encounters.ToArray(),
            before.RoadNetwork, collision, obstacles);
        ObstacleValidation.ValidatePlacement(gameplay, token);
        ValidateActivities(gameplay);
        clock.Stop();
        return new WorldGenerationResult(terrain, [.. result.Timings, new(WorldOverrideLayer.PassName, clock.ElapsedMilliseconds)],
            result.Elapsed + clock.Elapsed, result.MaxDegreeOfParallelism, gameplay, result.Hydrology,
            [.. result.GenerationPasses ?? [], new(WorldOverrideLayer.PassName, 1)], result.TraversalRules)
        {
            GameplayConstructionTimings = result.GameplayConstructionTimings,
        };
    }

    private static WorldObstacle[] ApplyObstacles(WorldMap terrain, GameplayWorld before, GameplayReservation[] reservations,
        WorldOverrideLayer layer, CancellationToken token, out WorldTileCollision[]? collision)
    {
        var obstacles = before.Obstacles.ToList();
        var scale = terrain.Scale;
        foreach (var removal in layer.RemoveObstacles)
        {
            int matches = obstacles.RemoveAll(item => item.ArchetypeId == removal.Archetype &&
                (int)(item.WorldX / scale.TileSize) == removal.X && (int)(item.WorldY / scale.TileSize) == removal.Y);
            if (matches != 1)
                throw new GameplayGenerationException($"Expected one '{removal.Archetype}' anchored at ({removal.X}, {removal.Y}), found {matches}.");
        }
        if (layer.RemoveObstacles.Length == 0 && layer.PlaceObstacles.Length == 0)
        {
            collision = before.Collision.IsEmpty ? null : before.Collision.ToArray();
            return obstacles.ToArray();
        }

        var masks = new WorldTileCollision[terrain.TileCount];
        var occupied = new HashSet<int>();
        var footprint = new List<int>();
        var protectedTiles = layer.PlaceObstacles.Length == 0 ? [] : ObstacleProtection.Build(before.Regions, reservations,
            before.Routes, before.RoadNetwork, before.Landmarks, before.Sites, before.Encounters, token);
        foreach (var obstacle in obstacles)
            AddFootprint(obstacle, authored: false);
        foreach (var placement in layer.PlaceObstacles)
        {
            float itemScale = placement.Scale ?? 1f;
            if (string.IsNullOrWhiteSpace(placement.Archetype) || !terrain.InBounds(placement.X, placement.Y) ||
                !float.IsFinite(itemScale) || itemScale <= 0f || itemScale > 8 || !float.IsFinite(placement.RotationDegrees) ||
                placement.RotationDegrees < 0 || placement.RotationDegrees >= 360)
                throw new GameplayGenerationException($"Invalid obstacle placement at ({placement.X}, {placement.Y}).");
            var item = new WorldObstacle(placement.Archetype, (placement.X + .5f) * scale.TileSize, (placement.Y + .5f) * scale.TileSize,
                itemScale, placement.Variant, placement.RotationDegrees, WorldTileCollision.None);
            var definition = ObstacleFootprintRaster.CandidateFor(item).Archetype;
            if ((uint)item.Variant >= (uint)definition.Variants ||
                definition.Rotation == ObstacleRotation.Fixed && item.RotationDegrees != 0 ||
                definition.Rotation == ObstacleRotation.QuarterTurns && item.RotationDegrees % 90 != 0 ||
                StructureCatalogue.BuiltIn.ContainsKey(definition.Id) && item.Scale != 1f)
                throw new GameplayGenerationException($"'{item.ArchetypeId}' does not support the requested scale, variant or rotation.");
            if (!ObstacleCatalogue.BuiltIn.ContainsKey(definition.Id) && !StructureCatalogue.BuiltIn.ContainsKey(definition.Id) &&
                !(before.Profile.ExtraObstacles.HasFlag(WorldObstacleLayers.Low) && ObstacleCatalogue.Low.ContainsKey(definition.Id)) &&
                !(before.Profile.ExtraObstacles.HasFlag(WorldObstacleLayers.Concealment) && ObstacleCatalogue.Concealment.ContainsKey(definition.Id)) &&
                !(before.Profile.ExtraObstacles.HasFlag(WorldObstacleLayers.Hazards) && ObstacleCatalogue.Hazards.ContainsKey(definition.Id)) &&
                !(before.Profile.ExtraObstacles.HasFlag(WorldObstacleLayers.SignatureBiomes) && ObstacleCatalogue.Signature.ContainsKey(definition.Id)) &&
                !((before.Profile.UseAuthoredTemplates || before.Profile.ArenaCoverTemplate is not null) && ObstacleCatalogue.Authored.ContainsKey(definition.Id)))
                throw new InvalidDataException($"The recipe does not pin the catalogue for '{item.ArchetypeId}'.");
            item = item with { Collision = ObstaclePlacement.FlagsFor(definition.Collision) };
            AddFootprint(item, authored: true);
            obstacles.Add(item);
        }
        collision = obstacles.Count == 0 ? null : masks;
        return obstacles.ToArray();

        void AddFootprint(WorldObstacle obstacle, bool authored)
        {
            token.ThrowIfCancellationRequested();
            if (!ObstacleFootprintRaster.Rasterize(ObstacleFootprintRaster.CandidateFor(obstacle), terrain, scale, footprint))
                throw new GameplayGenerationException($"Obstacle '{obstacle.ArchetypeId}' extends outside the map.");
            foreach (int index in footprint)
            {
                if (authored && (occupied.Contains(index) ||
                    (protectedTiles[index] & (GameplayReservation.ObstacleKeepOut | GameplayReservation.NoSpawn)) != 0 ||
                    !before.Traversal.Rules.AllowsSiteOrLanding(terrain.Tiles[index].Biome) ||
                    terrain.IsCliff(index % terrain.Width, index / terrain.Width)))
                    throw new GameplayGenerationException($"Obstacle '{obstacle.ArchetypeId}' overlaps protected terrain or another object.");
                masks[index] |= obstacle.Collision;
                occupied.Add(index);
            }
        }
    }

    private static void ValidateActivities(GameplayWorld world)
    {
        var traversal = world.Traversal;
        foreach (var landmark in world.Landmarks)
        {
            float radius = landmark.Template is null ? landmark.Radius + world.Profile.PlayerRadius
                : Math.Max(world.Profile.MinimumRouteWidth, world.Profile.ArenaExitWidth) / 2f;
            if (world.Regions.RegionAt(landmark.Center.X, landmark.Center.Y) == 0 ||
                !traversal.CanOccupy(landmark.Center.X, landmark.Center.Y, radius) ||
                landmark.Entrances.Concat(landmark.Template?.Entrances ?? []).Any(entrance =>
                    !traversal.CanOccupy(entrance.X, entrance.Y, world.Profile.ArenaExitWidth / 2f)))
                throw new GameplayGenerationException($"An override obstructs landmark '{landmark.Name}' or its entrances.");
        }
        foreach (var site in world.Sites)
            if (world.Regions.RegionAt(site.Center.X, site.Center.Y) != site.RegionId ||
                !traversal.CanOccupy(site.Arrival.X, site.Arrival.Y) ||
                !traversal.CanOccupy(site.Retreat.X, site.Retreat.Y))
                throw new GameplayGenerationException($"An override obstructs site '{site.Name}' or its approach.");
    }

    private static IEnumerable<int> TilesIn(TileRectangle bounds, WorldMap map, CancellationToken token)
    {
        if (!map.InBounds(bounds.X, bounds.Y) || bounds.Width < 1 || bounds.Height < 1 ||
            bounds.Width > map.Width - bounds.X || bounds.Height > map.Height - bounds.Y)
            throw new InvalidDataException("An override rectangle extends outside the gameplay raster.");
        for (int y = bounds.Y; y < bounds.Y + bounds.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = bounds.X; x < bounds.X + bounds.Width; x++)
                yield return map.Index(x, y);
        }
    }
}
