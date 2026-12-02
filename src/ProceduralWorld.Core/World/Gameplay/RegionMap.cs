using ProceduralWorld.Core.Noise;

namespace ProceduralWorld.Core.World.Gameplay;

public sealed class RegionMap
{
    private readonly ushort[] _regions;

    internal RegionMap(TraversalMap traversal, ConnectivityMap connectivity, int playableAreaId, ushort[] regions, List<WorldRegion> definitions)
    {
        Traversal = traversal;
        Connectivity = connectivity;
        PlayableAreaId = playableAreaId;
        _regions = regions;
        Regions = definitions.AsReadOnly();
    }

    public TraversalMap Traversal { get; }
    public ConnectivityMap Connectivity { get; }
    public int PlayableAreaId { get; }
    public IReadOnlyList<WorldRegion> Regions { get; }
    public ushort RegionAt(int x, int y) => Traversal.Terrain.InBounds(x, y) ? _regions[y * Traversal.Terrain.Width + x] : (ushort)0;
    internal ReadOnlySpan<ushort> Labels => _regions;
}

public static class RegionPlanner
{
    public static RegionMap Build(TraversalMap traversal, TilePosition entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(traversal);
        var connectivity = ConnectivityMap.Build(traversal, traversal.Profile.PlayerRadius, cancellationToken);
        int playableArea = connectivity.AreaAt(entry.X, entry.Y);
        if (playableArea == 0) throw new ArgumentException("Entry must have player clearance.", nameof(entry));

        var terrain = traversal.Terrain;
        var (anchors, labels) = traversal.Profile.FollowTerrainRegions
            ? TerrainRegionGrowth.Build(traversal, connectivity, playableArea, entry, cancellationToken)
            : GrowFromNearestAnchor(traversal, connectivity, playableArea, entry, cancellationToken);
        var regions = DescribeRegions(traversal, labels, anchors, null, cancellationToken);
        if (traversal.Profile.ContentDensity?.SiteDensityVariation is { } variation)
            ApplySiteDensity(regions, terrain.Options.Seed, traversal.Scale.TileSize, variation);
        return new RegionMap(traversal, connectivity, playableArea, labels, regions);
    }

    private static (List<int> Anchors, ushort[] Labels) GrowFromNearestAnchor(TraversalMap traversal, ConnectivityMap connectivity,
        int playableArea, TilePosition entry, CancellationToken cancellationToken)
    {
        var terrain = traversal.Terrain;
        int width = terrain.Width;
        var anchors = new List<int> { terrain.Index(entry.X, entry.Y) };
        int minimumSpacing = Math.Max(2, (int)(traversal.Profile.ArenaRadius / traversal.Scale.TileSize));
        while (anchors.Count < traversal.Profile.RegionCount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int best = -1;
            long bestDistance = (long)minimumSpacing * minimumSpacing;
            foreach (int candidate in CandidateGrid.Indices(width, terrain.Height, 4096, cancellationToken))
            {
                if (connectivity.Labels[candidate] != playableArea) continue;
                long nearest = long.MaxValue;
                foreach (int anchor in anchors)
                {
                    long deltaX = candidate % width - anchor % width;
                    long deltaY = candidate / width - anchor / width;
                    nearest = Math.Min(nearest, deltaX * deltaX + deltaY * deltaY);
                }
                if (nearest <= bestDistance) continue;
                bestDistance = nearest;
                best = candidate;
            }
            if (best < 0) break;
            anchors.Add(best);
        }

        var labels = new ushort[terrain.TileCount];
        var frontier = new Queue<int>();
        for (int region = 0; region < anchors.Count; region++)
        {
            labels[anchors[region]] = (ushort)(region + 1);
            frontier.Enqueue(anchors[region]);
        }
        int visited = 0;
        while (frontier.TryDequeue(out int current))
        {
            if ((visited++ & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            int column = current % width;
            int row = current / width;
            Grow(column - 1, row);
            Grow(column + 1, row);
            Grow(column, row - 1);
            Grow(column, row + 1);

            void Grow(int nextX, int nextY)
            {
                if (connectivity.AreaAt(nextX, nextY) != playableArea) return;
                int next = nextY * width + nextX;
                if (labels[next] != 0) return;
                labels[next] = labels[current];
                frontier.Enqueue(next);
            }
        }

        return (anchors, labels);
    }

    private static void ApplySiteDensity(List<WorldRegion> regions, int seed, float tileSize, double variation)
    {
        var noise = new GradientNoise(seed ^ 0x53495445);
        const float densityPatchSize = 500f;
        var rawWeights = new double[regions.Count];
        int totalTiles = 0;
        double weightedTiles = 0;
        for (int index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            float sample = noise.Sample(region.Anchor.X * tileSize / densityPatchSize, region.Anchor.Y * tileSize / densityPatchSize);
            double weight = Math.Max(.15, 1 + sample * 1.35 * variation);
            rawWeights[index] = weight;
            totalTiles += region.TileCount;
            weightedTiles += weight * region.TileCount;
        }
        double average = weightedTiles / totalTiles;
        for (int index = 0; index < regions.Count; index++)
            regions[index] = regions[index] with { SiteDensityWeight = rawWeights[index] / average };
    }

    internal static RegionMap RebuildAfterObstacles(RegionMap before, TraversalMap traversal, TilePosition entry,
        CancellationToken cancellationToken)
    {
        var connectivity = ConnectivityMap.Build(traversal, traversal.Profile.PlayerRadius, cancellationToken);
        int playableArea = connectivity.AreaAt(entry.X, entry.Y);
        if (playableArea == 0) throw new GameplayGenerationException("Obstacles blocked the primary landing.");
        var labels = before.Labels.ToArray();
        for (int index = 0; index < labels.Length; index++)
        {
            if (index % traversal.Terrain.Width == 0) cancellationToken.ThrowIfCancellationRequested();
            if (connectivity.Labels[index] != playableArea) labels[index] = 0;
        }

        var anchors = before.Regions.Select(region => traversal.Terrain.Index(region.Anchor.X, region.Anchor.Y)).ToArray();
        var regions = DescribeRegions(traversal, labels, anchors, before.Regions, cancellationToken);
        return new RegionMap(traversal, connectivity, playableArea, labels, regions);
    }

    internal static RegionMap Project(TraversalMap traversal, TilePosition entry, ushort[] labels,
        IReadOnlyList<WorldRegion> previous, CancellationToken cancellationToken) =>
        Project(traversal, ConnectivityMap.Build(traversal, traversal.Profile.PlayerRadius, cancellationToken),
            entry, labels, previous, cancellationToken);

    internal static RegionMap Project(TraversalMap traversal, ConnectivityMap connectivity, TilePosition entry, ushort[] labels,
        IReadOnlyList<WorldRegion> previous, CancellationToken cancellationToken)
    {
        int playableArea = connectivity.AreaAt(entry.X, entry.Y);
        if (playableArea == 0) throw new GameplayGenerationException("The projected landing has insufficient clearance.");
        var terrain = traversal.Terrain;
        int width = terrain.Width;
        var frontier = new Queue<int>();
        for (int index = 0; index < labels.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (connectivity.Labels[index] != playableArea) labels[index] = 0;
            else if (labels[index] != 0 && BordersUnlabelled(index)) frontier.Enqueue(index);
        }
        int expanded = 0;
        while (frontier.TryDequeue(out int index))
        {
            if ((expanded++ & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            Apply(index % width - 1, index / width, labels[index]);
            Apply(index % width + 1, index / width, labels[index]);
            Apply(index % width, index / width - 1, labels[index]);
            Apply(index % width, index / width + 1, labels[index]);
        }
        var anchors = previous.Select(region => terrain.Index(region.Anchor.X, region.Anchor.Y)).ToArray();
        var descriptions = DescribeRegions(traversal, labels, anchors, previous, cancellationToken);
        return new RegionMap(traversal, connectivity, playableArea, labels, descriptions);

        bool BordersUnlabelled(int index)
        {
            int x = index % width;
            int y = index / width;
            return Unlabelled(x - 1, y) || Unlabelled(x + 1, y) || Unlabelled(x, y - 1) || Unlabelled(x, y + 1);
        }

        bool Unlabelled(int x, int y) => connectivity.AreaAt(x, y) == playableArea && labels[terrain.Index(x, y)] == 0;

        void Apply(int x, int y, ushort label)
        {
            if (!Unlabelled(x, y)) return;
            int next = terrain.Index(x, y);
            labels[next] = label;
            frontier.Enqueue(next);
        }
    }

    private static List<WorldRegion> DescribeRegions(TraversalMap traversal, ushort[] labels, IReadOnlyList<int> anchors,
        IReadOnlyList<WorldRegion>? previous, CancellationToken cancellationToken)
    {
        var terrain = traversal.Terrain;
        int width = terrain.Width;
        var counts = new int[anchors.Count + 1];
        var dangerTotals = new double[counts.Length];
        var catalogue = previous is null && traversal.Profile.UseCatalogueThemes ? RegionThemeCatalogue.Current : null;
        int themeCount = catalogue?.Themes.Count ?? 4;
        var themeCounts = new int[counts.Length, themeCount];
        var names = new HashSet<string>(StringComparer.Ordinal);
        var neighbors = new SortedSet<ushort>[counts.Length];
        for (int region = 0; region < counts.Length; region++) neighbors[region] = [];
        for (int index = 0; index < labels.Length; index++)
        {
            if (index % width == 0) cancellationToken.ThrowIfCancellationRequested();
            ushort region = labels[index];
            if (region == 0) continue;
            counts[region]++;
            var tile = terrain.Tiles[index];
            dangerTotals[region] += tile.Danger;
            if (previous is null)
            {
                int theme = catalogue?.ThemeIndex(tile, traversal.Scale.TileSize) ?? (int)ThemeOf(tile, traversal.Scale.TileSize);
                themeCounts[region, theme]++;
            }
            if (index % width + 1 < width) AddNeighbor(labels[index + 1]);
            if (index + width < labels.Length) AddNeighbor(labels[index + width]);

            void AddNeighbor(ushort adjacent)
            {
                if (adjacent == 0 || adjacent == region) return;
                neighbors[region].Add(adjacent);
                neighbors[adjacent].Add(region);
            }
        }

        var regions = new List<WorldRegion>();
        for (ushort region = 1; region < counts.Length; region++)
        {
            if (previous is not null)
            {
                if (counts[region] == 0 || labels[anchors[region - 1]] != region)
                    throw new GameplayGenerationException("Obstacles blocked an existing region anchor.");
                regions.Add(previous[region - 1] with
                {
                    TileCount = counts[region],
                    AverageDanger = (float)(dangerTotals[region] / counts[region]),
                    Neighbors = Array.AsReadOnly(neighbors[region].ToArray()),
                });
                continue;
            }
            int theme = 0;
            for (int candidate = 1; candidate < themeCount; candidate++)
                if (themeCounts[region, candidate] > themeCounts[region, theme]) theme = candidate;
            var definition = catalogue?.Themes[theme];
            var identity = definition?.Family ?? (RegionTheme)theme;
            int anchor = anchors[region - 1];
            var location = new TilePosition(anchor % width, anchor / width);
            string name = definition is null ? $"{ThemeName(identity)} {region:00}"
                : RegionThemeCatalogue.Name(definition, terrain.Options.Seed, location, names);
            regions.Add(new WorldRegion(region, name, identity, location, counts[region],
                (float)(dangerTotals[region] / counts[region]), Array.AsReadOnly(neighbors[region].ToArray()))
            {
                ThemeId = definition?.Id,
                Modifiers = definition?.Modifiers,
            });
        }

        return regions;
    }

    internal static RegionTheme ThemeOf(WorldTile tile, float tileSize)
    {
        if (tile.ShoreDistance * tileSize < 32f) return RegionTheme.TidalFoundry;
        if (tile.Temperature < 0.3f || tile.Biome is BiomeId.RockyMountain or BiomeId.SnowPeak or BiomeId.AlpineMeadow)
            return RegionTheme.HighlandRemnant;
        return tile.Moisture < 0.4f ? RegionTheme.GlassBarrens : RegionTheme.RootboundArchive;
    }

    public static string ThemeName(RegionTheme theme) => theme switch
    {
        RegionTheme.TidalFoundry => "Tidal Foundry",
        RegionTheme.GlassBarrens => "Glass Barrens",
        RegionTheme.RootboundArchive => "Rootbound Archive",
        _ => "Highland Remnant",
    };
}
