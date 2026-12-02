namespace ProceduralWorld.Core.World.Gameplay;

internal static class EncounterPlanner
{
    private static readonly TilePosition[] SpawnOffsets =
        [new(0, 0), new(1, 0), new(-1, 0), new(0, 1), new(0, -1), new(1, 1), new(-1, 1), new(1, -1), new(-1, -1)];

    public static WorldEncounter[] Build(
        RegionMap regions,
        GameplayReservation[] reservations,
        IReadOnlyList<WorldLandmark> landmarks,
        IReadOnlyList<WorldSite> sites,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var traversal = regions.Traversal;
        var terrain = traversal.Terrain;
        float tileSize = traversal.Scale.TileSize;
        float actorRadius = traversal.Profile.PlayerRadius;
        var encounters = new List<WorldEncounter>();
        foreach (var landmark in landmarks)
        {
            var template = landmark.Template;
            Add(landmark.Id ?? $"landmark:{(int)landmark.Stage}", landmark.Name, landmark.Center, landmark.Radius,
                template is null ? landmark.Entrances : landmark.Entrances.Concat(template.Entrances).Distinct().ToArray(),
                null, landmark.Stage, template?.SpawnSockets,
                template is null ? null : AuthoredTilePattern.GetArena(template.TemplateId).EncounterPattern);
        }
        foreach (var site in sites)
            if (site.Kind == WorldSiteKind.PublicEvent)
                Add($"site:{site.Id}", site.Name, site.Center, site.Radius,
                    site.Template?.Entrances ?? Array.AsReadOnly(new[] { site.Arrival, site.Retreat }), site.Id, null,
                    site.Template?.SpawnSockets, null);
        return encounters.ToArray();

        void Add(string id, string name, TilePosition center, float radius, IReadOnlyList<TilePosition> entrances, int? siteId,
            ProgressionStage? stage, IReadOnlyList<TilePosition>? sockets, EncounterPattern? authoredPattern)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ushort regionId = regions.RegionAt(center.X, center.Y);
            float danger = terrain[center.X, center.Y].Danger;
            DangerTier tier = DangerScale.ToTier(danger);
            if (regionId == 0 || tier == DangerTier.Safe) return;
            int budget = 4 + (int)MathF.Round(danger * 20f);
            var region = regions.Regions[regionId - 1];
            if (region.Modifiers is { } modifiers) budget = Math.Max(1, (int)MathF.Round(budget * modifiers.EncounterBudgetMultiplier));
            int targetPoints = Math.Clamp(2 + budget / 5, 2, 8);
            float spawnRadius = Math.Max(0f, radius * 0.65f - actorRadius);
            int step = Math.Max(1, (int)MathF.Ceiling(Math.Max(actorRadius * 2f, radius * 0.35f) / tileSize));
            var spawns = new List<TilePosition>();
            int socketCount = sockets?.Count ?? SpawnOffsets.Length;
            for (int index = 0; index < socketCount; index++)
            {
                var position = sockets is not null ? sockets[index]
                    : new TilePosition(center.X + SpawnOffsets[index].X * step, center.Y + SpawnOffsets[index].Y * step);
                if (sockets is null && CrossingPlanner.SquaredDistance(position, center) * tileSize * tileSize > spawnRadius * spawnRadius) continue;
                if (regions.RegionAt(position.X, position.Y) != regionId ||
                    !SitePlacement.CanSpawn(regions, reservations, position, actorRadius, cancellationToken)) continue;
                spawns.Add(position);
                if (spawns.Count == targetPoints) break;
            }
            if (authoredPattern is not null && spawns.Count < 2)
                throw new GameplayGenerationException($"Arena encounter '{id}' needs two clear authored sockets.");
            if (spawns.Count == 0) return;
            var family = EncounterCatalog.FamilyFor(region.Theme);
            encounters.Add(new WorldEncounter(id, name, regionId, family, authoredPattern ?? EncounterCatalog.PatternFor(family), center,
                radius, Math.Max(actorRadius, radius - actorRadius), actorRadius, tier, budget, spawns.AsReadOnly(), entrances)
            {
                SiteId = siteId,
                Stage = stage,
            });
        }
    }
}
