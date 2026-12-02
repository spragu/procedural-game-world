using ProceduralWorld.Core.Noise;

namespace ProceduralWorld.Core.World.Gameplay;

internal static class SitePlanner
{
    internal const ulong SeedSalt = 0x53495445504C414EUL;

    public static WorldSite[] Plan(
        RegionMap regions,
        ReadOnlySpan<GameplayReservation> reservations,
        TilePosition entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(regions);
        ulong seed = WorldSeedStreams.Stream(regions.Traversal.Terrain.Options, "gameplay sites and encounters",
            unchecked((uint)regions.Traversal.Terrain.Options.Seed) ^ SeedSalt);
        return Plan(regions, reservations, entry, seed, cancellationToken);
    }

    private static WorldSite[] Plan(
        RegionMap regions,
        ReadOnlySpan<GameplayReservation> reservations,
        TilePosition entry,
        ulong seed,
        CancellationToken cancellationToken)
    {
        var traversal = regions.Traversal;
        var terrain = traversal.Terrain;
        var profile = traversal.Profile;
        cancellationToken.ThrowIfCancellationRequested();
        if (reservations.Length != terrain.TileCount) throw new ArgumentException("Reservation dimensions do not match the terrain.", nameof(reservations));
        var density = profile.ContentDensity;
        if (density is null && profile.SitesPerRegion == 0) return [];

        var candidates = new List<int>[regions.Regions.Count + 1];
        for (int region = 0; region < candidates.Length; region++) candidates[region] = [];
        foreach (int index in CandidateGrid.Indices(terrain.Width, terrain.Height, 16_384, cancellationToken))
        {
            ushort region = regions.Labels[index];
            if (region != 0 && reservations[index] == 0) candidates[region].Add(index);
        }

        var sites = new List<WorldSite>();
        double areaPerTile = (double)traversal.Scale.TileSize * traversal.Scale.TileSize;
        double allocatedSites = 0;
        foreach (var region in regions.Regions)
        {
            int target = profile.SitesPerRegion;
            double multiplier = region.Modifiers?.SiteDensityMultiplier ?? 1d;
            if (density is not null)
            {
                int previousBudget = GameplayContentDensity.Count(allocatedSites, 1, 0, int.MaxValue);
                allocatedSites += Math.Min(6, (region.TileCount * areaPerTile * (region.SiteDensityWeight ?? 1) / density.PlayableAreaPerSite) * multiplier);
                target = GameplayContentDensity.Count(allocatedSites, 1, 0, int.MaxValue) - previousBudget;
            }
            else if (region.Modifiers is not null)
                target = Math.Clamp((int)Math.Round(target * multiplier, MidpointRounding.AwayFromZero), 0, 6);
            int end = sites.Count + target;
            int attempts = density is null ? target : 6;
            for (int slot = 0; slot < attempts && sites.Count < end; slot++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var kind = (WorldSiteKind)(slot % 3);
                var recipe = SiteCatalog.Get(region.Theme, kind);
                var authored = profile.UseAuthoredTemplates ? AuthoredTilePattern.For(kind) : null;
                ulong slotSeed = unchecked(seed ^ ((ulong)region.Id << 32) ^ (ulong)(slot + 1) * 0x9E3779B97F4A7C15UL);
                var random = new SplitMix64(slotSeed);
                if (random.NextUInt() % (uint)recipe.RarityDenominator != 0 && density is null) continue;
                float radius = Math.Max(profile.PlayerRadius * (kind == WorldSiteKind.PublicEvent ? 6f : 4f), profile.ArenaRadius * recipe.RadiusScale);
                var ranked = new List<(int Index, uint Priority)>();
                foreach (int candidate in candidates[region.Id])
                {
                    uint priority = density is null ? random.NextUInt() : new SplitMix64(slotSeed ^ (ulong)candidate).NextUInt();
                    ranked.Add((candidate, priority));
                }
                ranked.Sort(static (left, right) =>
                {
                    int priority = left.Priority.CompareTo(right.Priority);
                    return priority != 0 ? priority : left.Index.CompareTo(right.Index);
                });

                foreach (var candidate in ranked)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var position = new TilePosition(candidate.Index % terrain.Width, candidate.Index / terrain.Width);
                    float danger = terrain.Tiles[candidate.Index].Danger;
                    if (danger < recipe.MinimumDanger) continue;
                    bool tooClose = false;
                    foreach (var existing in sites)
                    {
                        float separation = Math.Max(profile.MinimumSiteSpacing,
                            existing.Radius + radius + Math.Max(profile.MinimumRouteWidth, profile.PlayerRadius * 4f));
                        if (CrossingPlanner.SquaredDistance(position, existing.Center) * traversal.Scale.TileSize * traversal.Scale.TileSize >= separation * separation) continue;
                        tooClose = true;
                        break;
                    }
                    if (tooClose || !SitePlacement.CanPlace(regions, reservations, position, radius + profile.PlayerRadius * 2f, cancellationToken)) continue;

                    TilePosition arrival = position;
                    WorldTemplatePlacement? template = null;
                    if (authored is not null)
                    {
                        uint variant = new SplitMix64(slotSeed ^ (ulong)candidate.Index).NextUInt();
                        template = authored.Place(position, radius, traversal.Scale.TileSize, variant);
                        if (template.Entrances.Count < 2 || template.SpawnSockets.Count < 2 ||
                            template.SpawnSockets.Any(socket => regions.RegionAt(socket.X, socket.Y) != region.Id ||
                                !traversal.CanOccupy(socket.X, socket.Y, profile.PlayerRadius))) continue;
                        arrival = template.Entrances.MinBy(entrance => CrossingPlanner.SquaredDistance(entrance, entry));
                    }
                    else if (kind == WorldSiteKind.PublicEvent)
                    {
                        int approach = Math.Max(1, (int)MathF.Floor((radius - profile.PlayerRadius * 2f) / traversal.Scale.TileSize));
                        int deltaX = entry.X - position.X;
                        int deltaY = entry.Y - position.Y;
                        arrival = Math.Abs(deltaX) >= Math.Abs(deltaY)
                            ? new(position.X + (deltaX < 0 ? -approach : approach), position.Y)
                            : new(position.X, position.Y + (deltaY < 0 ? -approach : approach));
                    }
                    int id = density is null ? (region.Id - 1) * 6 + slot + 1 : WorldFeatureIdentity.Site(position);
                    sites.Add(new WorldSite(id, recipe.Id, recipe.Name, kind, region.Theme,
                        region.Id, position, radius, arrival, danger) { Template = template });
                    break;
                }
            }
        }

        return sites.ToArray();
    }

    public static WorldSite[] Build(
        RegionMap regions,
        WorldTile[] tiles,
        GameplayReservation[] reservations,
        TilePosition entry,
        ulong seed,
        CancellationToken cancellationToken)
    {
        var terrain = regions.Traversal.Terrain;
        if (tiles.Length != terrain.TileCount) throw new ArgumentException("Tile dimensions do not match the terrain.", nameof(tiles));
        var sites = Plan(regions, reservations, entry, seed, cancellationToken);
        Paint(regions, tiles, reservations, sites, cancellationToken);
        return sites;
    }

    internal static void Paint(RegionMap regions, WorldTile[] tiles, GameplayReservation[] reservations,
        IReadOnlyList<WorldSite> sites, CancellationToken cancellationToken)
    {
        var terrain = regions.Traversal.Terrain;
        float tileSize = regions.Traversal.Scale.TileSize;
        float arrivalRadius = regions.Traversal.Profile.PlayerRadius * 2f;
        foreach (var site in sites)
        {
            var pattern = site.Template is { } authored ? AuthoredTilePattern.Get(authored.TemplateId) : null;
            int cells = (int)MathF.Ceiling(site.Radius / tileSize);
            for (int row = Math.Max(0, site.Center.Y - cells); row <= Math.Min(terrain.Height - 1, site.Center.Y + cells); row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int column = Math.Max(0, site.Center.X - cells); column <= Math.Min(terrain.Width - 1, site.Center.X + cells); column++)
                {
                    float offsetX = (column - site.Center.X) * tileSize;
                    float offsetY = (row - site.Center.Y) * tileSize;
                    if (offsetX * offsetX + offsetY * offsetY > site.Radius * site.Radius) continue;
                    int index = terrain.Index(column, row);
                    reservations[index] |= GameplayReservation.OptionalSite;
                    var surface = pattern is null ? SiteTemplate.SurfaceAt(site, offsetX, offsetY, tileSize)
                        : pattern.SurfaceAt(offsetX, offsetY, site.Radius, site.Template!);
                    if (surface.HasValue) tiles[index] = CrossingPlanner.Surface(tiles[index], surface.Value);
                    if (site.Kind != WorldSiteKind.PublicEvent ||
                        IsArrival(column, row, site.Arrival) || IsArrival(column, row, site.Retreat))
                        reservations[index] |= GameplayReservation.NoSpawn;
                }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        bool IsArrival(int column, int row, TilePosition arrival)
        {
            float deltaX = (column - arrival.X) * tileSize;
            float deltaY = (row - arrival.Y) * tileSize;
            return deltaX * deltaX + deltaY * deltaY <= arrivalRadius * arrivalRadius;
        }
    }
}
