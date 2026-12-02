using ProceduralWorld.Core.Threading;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.Rendering;

public enum MapView
{
    Biome,
    Danger,
    Elevation,
    Temperature,
    Moisture,
    Gameplay,
    Regions,
    Clearance,
    Traversal,
    Reservations,
    Sites,
    Encounters,
    Hydrology,
    Roads,
    Obstacles,
}

/// <summary>
/// The slice of a world to rasterise, and how densely to sample it.
///
/// A 4096x4096 world is 16.7 million tiles; rendering all of them produces a
/// 268 MB RGBA buffer that no browser wants to receive. Sampling with a stride
/// lets the caller ask for a cheap overview (stride 4 = 1/16th the pixels) or a
/// full-detail crop of a small region, using exactly the same code path.
/// </summary>
public readonly record struct RenderRegion(int X, int Y, int Width, int Height, int Stride)
{
    /// <summary>Renders the whole map, choosing a stride that keeps the output under <paramref name="maxDimension"/> pixels.</summary>
    public static RenderRegion Overview(WorldMap map, int maxDimension = 1024)
    {
        int longest = Math.Max(map.Width, map.Height);
        int stride = Math.Max(1, (int)MathF.Ceiling(longest / (float)maxDimension));
        return new RenderRegion(0, 0, map.Width, map.Height, stride);
    }

    /// <summary>Output width in pixels.</summary>
    public int PixelWidth => (Width + Stride - 1) / Stride;

    /// <summary>Output height in pixels.</summary>
    public int PixelHeight => (Height + Stride - 1) / Stride;

    internal RenderRegion Normalise(WorldMap map)
    {
        int stride = Math.Max(1, Stride);
        int x = Math.Clamp(X, 0, Math.Max(0, map.Width - 1));
        int y = Math.Clamp(Y, 0, Math.Max(0, map.Height - 1));
        int w = Width <= 0 ? map.Width - x : Math.Min(Width, map.Width - x);
        int h = Height <= 0 ? map.Height - y : Math.Min(Height, map.Height - y);
        return new RenderRegion(x, y, w, h, stride);
    }
}

public sealed record RenderOptions
{
    public MapView View { get; init; } = MapView.Biome;

    /// <summary>Directional hillshading strength. 0 disables relief entirely.</summary>
    public float Relief { get; init; } = 1f;

    /// <summary>Tints land by its danger tier so difficulty rings read at a glance.</summary>
    public bool ShowDangerTint { get; init; } = true;

    /// <summary>Draws a thin dark line along the land/water boundary.</summary>
    public bool ShowCoastline { get; init; } = true;

    /// <summary>Which slice of the map to draw. Defaults to the whole map at full detail.</summary>
    public RenderRegion? Region { get; init; }

    public GameplayWorld? Gameplay { get; init; }
    public WorldHydrology? Hydrology { get; init; }

    public bool ShowProgression { get; init; } = true;

    public int SelectedSiteId { get; init; }
    public int SelectedRoadId { get; init; }
}

/// <summary>
/// Rasterises a <see cref="WorldMap"/> to a straight RGBA8 buffer. The caller is
/// responsible for scaling it up (the Blazor client hands it to a canvas and lets
/// the GPU do nearest-neighbour zoom).
/// </summary>
public static class WorldRenderer
{
    private static readonly Rgb[] RegionColors =
    [
        new(102, 179, 155), new(226, 158, 127), new(120, 169, 219), new(213, 191, 104),
        new(180, 156, 195), new(166, 195, 111), new(218, 143, 164), new(127, 192, 200),
        new(191, 181, 156), new(141, 161, 137), new(166, 182, 219), new(202, 167, 113),
    ];

    public static bool RequiresGameplay(MapView view) => view is MapView.Gameplay or MapView.Regions or MapView.Clearance or MapView.Traversal
        or MapView.Reservations or MapView.Sites or MapView.Encounters or MapView.Roads or MapView.Obstacles;

    public static Rgb ObstacleColor => new(246, 135, 105);
    public static Rgb ObstacleKeepOutColor => new(80, 165, 168);

    public static Rgb RoadColor(RoadKind kind) => kind switch
    {
        RoadKind.RegionalLoop => new(94, 205, 180),
        RoadKind.CoastalApproach => new(231, 198, 119),
        _ => new(235, 135, 157),
    };

    public static Rgb RegionColor(ushort id) => id == 0 ? new Rgb(65, 72, 75) : RegionColors[(id - 1) % RegionColors.Length];

    public static Rgb ProgressionColor(ProgressionStage stage) => stage switch
    {
        ProgressionStage.Frontier => new Rgb(227, 175, 103),
        ProgressionStage.Heartland => new Rgb(135, 164, 229),
        _ => new Rgb(86, 205, 210),
    };

    public static Rgb SiteColor(WorldSiteKind kind) => kind switch
    {
        WorldSiteKind.Discovery => new Rgb(239, 202, 112),
        WorldSiteKind.PublicEvent => new Rgb(105, 219, 170),
        _ => new Rgb(233, 139, 161),
    };

    public static Rgb EncounterColor(EncounterFamily family) => family switch
    {
        EncounterFamily.FoundryConstructs => new Rgb(99, 195, 191),
        EncounterFamily.PrismWardens => new Rgb(229, 183, 102),
        EncounterFamily.ArchiveSentinels => new Rgb(147, 197, 114),
        _ => new Rgb(137, 165, 229),
    };

    /// <summary>Number of bytes <see cref="RenderRgba"/> will return for the given options.</summary>
    public static int BufferSize(WorldMap map, RenderOptions? options = null)
    {
        var region = (options?.Region ?? new RenderRegion(0, 0, map.Width, map.Height, 1)).Normalise(map);
        return region.PixelWidth * region.PixelHeight * 4;
    }

    /// <summary>Renders to a tightly packed RGBA buffer of PixelWidth * PixelHeight * 4 bytes.</summary>
    public static byte[] RenderRgba(WorldMap map, RenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        options ??= new RenderOptions();
        if (RequiresGameplay(options.View) && options.Gameplay is null)
            throw new ArgumentException("This view requires a generated gameplay layout.", nameof(options));
        if (options.Gameplay is { } gameplay && !ReferenceEquals(gameplay.Terrain, map))
            throw new ArgumentException("Gameplay data belongs to a different world.", nameof(options));

        var region = (options.Region ?? new RenderRegion(0, 0, map.Width, map.Height, 1)).Normalise(map);

        int pw = region.PixelWidth;
        int ph = region.PixelHeight;
        var buffer = GC.AllocateUninitializedArray<byte>(pw * ph * 4);
        var roadOverlay = options.View == MapView.Roads ? RoadNetworkOverlay.Build(options.Gameplay!, region, options.SelectedRoadId) : null;
        var keepOut = options.View == MapView.Obstacles ? options.Gameplay!.GetObstacleKeepOut() : null;
        float sea = map.Options.SeaLevel;
        int stride = region.Stride;

        // Rows are independent, so large renders scale across cores. Dedicated
        // threads rather than the pool, for the reasons documented on RowPartitioner.
        int degree = pw * ph >= 65_536 ? Environment.ProcessorCount : 1;

        RowPartitioner.For(ph, degree, py =>
        {
            int ty = region.Y + py * stride;
            int o = py * pw * 4;

            for (int px = 0; px < pw; px++)
            {
                int tx = region.X + px * stride;
                var tile = SampleTile(map, tx, ty, stride, options.View, region.X + region.Width, region.Y + region.Height,
                    options.Gameplay, keepOut, out int sampleX, out int sampleY);
                var color = keepOut is null ? ColorOf(map, tile, sampleX, sampleY, stride, sea, options)
                    : ObstaclePriority(options.Gameplay!, keepOut, sampleX, sampleY) switch
                    {
                        2 => ObstacleColor,
                        1 => ObstacleKeepOutColor,
                        _ => BiomeColor(tile, sea).Scale(0.55f),
                    };
                if (roadOverlay is not null && roadOverlay[py * pw + px] != 0)
                    color = RoadNetworkOverlay.Color(roadOverlay[py * pw + px]);

                buffer[o] = color.R;
                buffer[o + 1] = color.G;
                buffer[o + 2] = color.B;
                buffer[o + 3] = 255;
                o += 4;
            }
        });

        if (options.View == MapView.Hydrology && options.Hydrology?.Waterfalls is { } waterfalls)
            foreach (var waterfall in waterfalls)
            {
                if (waterfall.Crest.X < region.X || waterfall.Crest.Y < region.Y ||
                    waterfall.Crest.X >= region.X + region.Width || waterfall.Crest.Y >= region.Y + region.Height) continue;
                int x = (waterfall.Crest.X - region.X) / stride;
                int y = (waterfall.Crest.Y - region.Y) / stride;
                for (int row = Math.Max(0, y - 1); row <= Math.Min(ph - 1, y + 1); row++)
                    for (int column = Math.Max(0, x - 1); column <= Math.Min(pw - 1, x + 1); column++)
                    {
                        int color = (row * pw + column) * 4;
                        buffer[color] = 224;
                        buffer[color + 1] = 254;
                        buffer[color + 2] = 255;
                    }
            }

        return buffer;
    }

    public static bool TryPick(WorldMap map, RenderOptions options, int pixelX, int pixelY, out TilePosition position, out WorldTile tile)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(options);
        var region = (options.Region ?? new RenderRegion(0, 0, map.Width, map.Height, 1)).Normalise(map);
        position = default;
        tile = default;
        if ((uint)pixelX >= (uint)region.PixelWidth || (uint)pixelY >= (uint)region.PixelHeight) return false;
        var keepOut = options.View == MapView.Obstacles ? options.Gameplay?.GetObstacleKeepOut() : null;
        tile = SampleTile(map, region.X + pixelX * region.Stride, region.Y + pixelY * region.Stride, region.Stride,
            options.View, region.X + region.Width, region.Y + region.Height, options.Gameplay, keepOut,
            out int sampleX, out int sampleY);
        position = new(sampleX, sampleY);
        return true;
    }

    private static WorldTile SampleTile(
        WorldMap map,
        int x,
        int y,
        int stride,
        MapView view,
        int limitX,
        int limitY,
        GameplayWorld? gameplay,
        ObstacleKeepOutField? keepOut,
        out int sampleX,
        out int sampleY)
    {
        sampleX = x;
        sampleY = y;
        var tile = map.Clamped(x, y);

        if (view is not (MapView.Biome or MapView.Gameplay or MapView.Sites or MapView.Hydrology or MapView.Roads or MapView.Obstacles) || stride <= 1)
            return tile;

        int maxX = Math.Min(limitX, x + stride);
        int maxY = Math.Min(limitY, y + stride);
        int priority = Priority(tile, x, y);

        for (int candidateY = y; candidateY < maxY; candidateY++)
        {
            for (int candidateX = x; candidateX < maxX; candidateX++)
            {
                var candidate = map[candidateX, candidateY];
                int candidatePriority = Priority(candidate, candidateX, candidateY);
                if (candidatePriority <= priority) continue;

                sampleX = candidateX;
                sampleY = candidateY;
                tile = candidate;
                priority = candidatePriority;
            }
        }

        return tile;

        int Priority(WorldTile value, int column, int row) => keepOut is not null && gameplay is not null
            ? ObstaclePriority(gameplay, keepOut, column, row)
            : view == MapView.Hydrology ? WaterPriority(value) : FeaturePriority(value.Biome);
    }

    private static int ObstaclePriority(GameplayWorld gameplay, ObstacleKeepOutField keepOut, int x, int y)
    {
        if (gameplay.CollisionAt(x, y) != WorldTileCollision.None) return 2;
        return keepOut.Allows(x, y, gameplay.Traversal.Scale.TileSize * 0.5f) ? 0 : 1;
    }

    private static int FeaturePriority(BiomeId biome) => biome switch
    {
        BiomeId.RiverBridge => 4,
        BiomeId.RuinCourt or BiomeId.MeridianInlay => 3,
        BiomeId.AncientRoad => 2,
        BiomeId.River or BiomeId.Stream => 1,
        _ => 0,
    };

    private static Rgb ColorOf(WorldMap map, in WorldTile tile, int x, int y, int stride, float sea, RenderOptions options)
    {
        if (options.View == MapView.Hydrology) return HydrologyColor(tile, sea);
        if (RequiresGameplay(options.View)) return GameplayColor(tile, x, y, stride, sea, options);
        Rgb color = options.View switch
        {
            MapView.Danger => DangerRamp(tile),
            MapView.Elevation => ElevationRamp(tile, sea),
            MapView.Temperature => TemperatureRamp(tile),
            MapView.Moisture => MoistureRamp(tile),
            _ => BiomeColor(tile, sea),
        };

        if (options.View == MapView.Danger && options.ShowProgression && options.Gameplay is { } progression)
        {
            var reservation = progression.ReservationAt(x, y);
            if ((reservation & (GameplayReservation.PrimaryRoute | GameplayReservation.AlternateRoute | GameplayReservation.NetworkRoad)) != 0)
                color = Rgb.Lerp(color, new Rgb(245, 236, 203), 0.55f);
            return ProgressionMarkers(color, progression, x, y, stride);
        }

        if (options.View != MapView.Biome) return color;

        // Directional hillshade from the north-west, the cartographic convention.
        if (options.Relief > 0f && !tile.IsWater)
        {
            float shade = Hillshade(map, x, y, stride);
            color = color.Scale(1f + (shade - 1f) * options.Relief);
        }

        // Depth darkening so open water reads as volume rather than a flat plane.
        if (tile.IsWater)
        {
            float depth = tile.WaterDepth(sea);
            color = color.Scale(1f - depth * 0.35f);
        }

        if (options.ShowDangerTint && !tile.IsWater)
        {
            var tint = BiomePalette.DangerColor(tile.Tier);
            float amount = Math.Clamp(tile.Danger, 0f, 1f) * 0.16f;
            color = Rgb.Lerp(color, tint, amount);
        }

        if (options.ShowCoastline && IsCoastEdge(map, x, y, stride))
            color = color.Scale(0.62f);

        return color;
    }

    private static int WaterPriority(in WorldTile tile) => tile.Biome == BiomeId.Lake ? 256 :
        tile.RiverFlow > 0.1f ? 512 + (int)(tile.RiverFlow * 255f) : 0;

    public static Rgb HydrologyColor(in WorldTile tile, float seaLevel)
    {
        if (tile.Biome == BiomeId.Lake) return new Rgb(109, 148, 215);
        if (tile.RiverFlow > 0.5f) return tile.Biome == BiomeId.Glacier
            ? new Rgb(207, 232, 239) : new Rgb(65, 176, 223);
        if (tile.RiverFlow > 0.1f) return new Rgb(108, 212, 169);
        if (tile.Elevation < seaLevel) return new Rgb(24, 48, 65);
        return Rgb.Lerp(new Rgb(53, 66, 60), new Rgb(111, 126, 104), tile.LandHeight(seaLevel));
    }

    private static Rgb GameplayColor(in WorldTile tile, int x, int y, int stride, float sea, RenderOptions options)
    {
        var gameplay = options.Gameplay!;
        var reservation = gameplay.ReservationAt(x, y);
        var traversal = gameplay.Traversal;
        ushort region = gameplay.Regions.RegionAt(x, y);
        var blocked = new Rgb(29, 44, 55);
        Rgb color;

        if (options.View == MapView.Roads)
        {
            color = BiomeColor(tile, sea).Scale(0.45f);
        }
        else if (options.View == MapView.Sites)
        {
            color = BiomeColor(tile, sea).Scale(0.5f);
            if (gameplay.SiteAt(x, y) is { } site) color = SiteSurfaceColor(site, tile, x, y, stride, site.Id == options.SelectedSiteId);
        }
        else if (options.View == MapView.Encounters)
        {
            color = BiomeColor(tile, sea).Scale(0.4f);
            if (gameplay.EncounterAt(x, y) is { } encounter)
            {
                float tileSize = traversal.Scale.TileSize;
                color = EncounterColor(encounter.Family).Scale(0.8f);
                if ((reservation & GameplayReservation.NoSpawn) != 0) return new Rgb(213, 120, 142);
                float distance = MathF.Sqrt((x - encounter.Center.X) * (x - encounter.Center.X) +
                    (y - encounter.Center.Y) * (y - encounter.Center.Y)) * tileSize;
                if (Math.Abs(distance - encounter.LeashRadius) <= stride * tileSize) color = color.Scale(0.45f);
                foreach (var spawn in encounter.SpawnPoints)
                {
                    float deltaX = (x - spawn.X) * tileSize;
                    float deltaY = (y - spawn.Y) * tileSize;
                    float markerRadius = Math.Max(encounter.ActorRadius, stride * tileSize);
                    if (deltaX * deltaX + deltaY * deltaY <= markerRadius * markerRadius) return new Rgb(245, 248, 238);
                }
            }
        }
        else if (options.View == MapView.Regions)
        {
            color = region == 0 ? BiomeColor(tile, sea).Scale(0.45f) : RegionColor(region);
            if (region != 0 && (gameplay.Regions.RegionAt(x + stride, y) != region || gameplay.Regions.RegionAt(x, y + stride) != region))
                color = color.Scale(0.55f);
        }
        else if (options.View == MapView.Traversal)
        {
            color = !traversal.CanOccupy(x, y) ? (gameplay.Terrain.IsCliff(x, y) ? new Rgb(171, 116, 93) : blocked)
                : region == 0 ? new Rgb(223, 172, 102) : new Rgb(102, 181, 146);
        }
        else if (options.View == MapView.Clearance)
        {
            float clearance = traversal.ClearanceAt(x, y);
            color = clearance < gameplay.Profile.PlayerRadius ? blocked :
                Rgb.Lerp(new Rgb(220, 131, 100), new Rgb(118, 221, 197), clearance / (gameplay.Profile.ArenaRadius + gameplay.Profile.PlayerRadius));
        }
        else if (options.View == MapView.Reservations)
        {
            color = (reservation & GameplayReservation.NoBuild) != 0 ? new Rgb(145, 169, 231) :
                (reservation & GameplayReservation.NoSpawn) != 0 ? new Rgb(225, 125, 143) :
                gameplay.CanSpawnAt(x, y) ? new Rgb(110, 164, 132) : blocked;
        }
        else
        {
            color = BiomeColor(tile, sea).Scale(0.85f);
            if ((reservation & GameplayReservation.NetworkRoad) != 0) color = RoadColor(RoadKind.RegionalLoop);
            if (gameplay.SiteAt(x, y) is { } site) color = SiteSurfaceColor(site, tile, x, y, stride, site.Id == options.SelectedSiteId);
            if ((reservation & GameplayReservation.AlternateRoute) != 0) color = new Rgb(235, 135, 157);
            if ((reservation & GameplayReservation.PrimaryRoute) != 0) color = new Rgb(231, 198, 119);
            if ((reservation & GameplayReservation.Arena) != 0 && gameplay.LandmarkAt(x, y) is { } landmark)
            {
                color = ProgressionColor(landmark.Stage);
                if (tile.Biome == BiomeId.MeridianInlay) color = color.Scale(0.48f);
            }
            if (tile.Biome == BiomeId.RiverBridge) color = new Rgb(227, 231, 231);
        }

        if (options.View is MapView.Gameplay or MapView.Regions)
            return ProgressionMarkers(color, gameplay, x, y, stride);

        return color;
    }

    private static Rgb SiteSurfaceColor(WorldSite site, in WorldTile tile, int x, int y, int stride, bool selected)
    {
        var color = SiteColor(site.Kind);
        if (selected) color = new Rgb(250, 249, 235);
        int deltaX = Math.Abs(x - site.Center.X);
        int deltaY = Math.Abs(y - site.Center.Y);
        int marker = Math.Max(1, stride * 2);
        bool centerMark = site.Kind switch
        {
            WorldSiteKind.Discovery => deltaX + deltaY <= marker,
            WorldSiteKind.DungeonEntrance => Math.Max(deltaX, deltaY) <= marker && (deltaY >= marker - stride || deltaX >= marker - stride),
            _ => deltaX * deltaX + deltaY * deltaY <= marker * marker,
        };
        if (centerMark) return color;
        return color.Scale(tile.Biome == BiomeId.MeridianInlay ? 0.42f : 0.7f);
    }

    private static Rgb ProgressionMarkers(Rgb color, GameplayWorld gameplay, int x, int y, int stride)
    {
        int markerRadius = Math.Max(2, stride * 3);
        int entryDistance = Math.Abs(x - gameplay.Entry.X) + Math.Abs(y - gameplay.Entry.Y);
        if (entryDistance <= markerRadius) return entryDistance >= markerRadius - stride ? new Rgb(20, 57, 44) : new Rgb(44, 241, 177);
        foreach (var landmark in gameplay.Landmarks)
        {
            int distance = Math.Abs(x - landmark.Center.X) + Math.Abs(y - landmark.Center.Y);
            if (distance > markerRadius) continue;
            var marker = ProgressionColor(landmark.Stage);
            return distance >= markerRadius - stride ? marker.Scale(0.3f) : Rgb.Lerp(marker, new Rgb(245, 252, 241), 0.7f);
        }
        return color;
    }

    private static Rgb BiomeColor(in WorldTile tile, float sea)
    {
        // Use a per-biome-relevant scalar to pick where inside the biome's own
        // gradient this tile sits, so a forest is not one flat green rectangle.
        float t = tile.IsWater
            ? 1f - tile.WaterDepth(sea)
            : Math.Clamp(tile.LandHeight(sea) * 1.8f + tile.Moisture * 0.35f, 0f, 1f);

        return BiomePalette.Shade(tile.Biome, t);
    }

    /// <summary>
    /// Samples neighbours a full stride away so relief stays visible when the map is
    /// downsampled - taking adjacent tiles at stride 8 would compare two points that
    /// are 1/8th of a pixel apart and wash the shading out completely.
    /// </summary>
    private static float Hillshade(WorldMap map, int x, int y, int stride)
    {
        float l = map.Clamped(x - stride, y).Elevation;
        float r = map.Clamped(x + stride, y).Elevation;
        float u = map.Clamped(x, y - stride).Elevation;
        float d = map.Clamped(x, y + stride).Elevation;

        // Light from the north-west: positive when the slope faces the light.
        float lit = ((l - r) + (u - d)) * 6.5f / stride;
        return Math.Clamp(1f + lit, 0.62f, 1.42f);
    }

    private static bool IsCoastEdge(WorldMap map, int x, int y, int stride)
    {
        bool water = map.Clamped(x, y).IsWater;

        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                if (map.Clamped(x + dx * stride, y + dy * stride).IsWater != water) return true;
            }
        }

        return false;
    }

    private static Rgb DangerRamp(in WorldTile tile)
    {
        var c = BiomePalette.DangerColor(tile.Tier);
        float within = Math.Clamp(tile.Danger, 0f, 1f);
        return c.Scale(0.72f + within * 0.42f);
    }

    private static Rgb ElevationRamp(in WorldTile tile, float sea)
    {
        if (tile.Elevation < sea)
        {
            float d = tile.WaterDepth(sea);
            return Rgb.Lerp(new Rgb(120, 190, 225), new Rgb(6, 18, 46), d);
        }

        float t = tile.LandHeight(sea);
        if (t < 0.5f) return Rgb.Lerp(new Rgb(64, 128, 72), new Rgb(206, 190, 118), t * 2f);
        return Rgb.Lerp(new Rgb(206, 190, 118), new Rgb(252, 252, 255), (t - 0.5f) * 2f);
    }

    private static Rgb TemperatureRamp(in WorldTile tile)
    {
        float t = Math.Clamp(tile.Temperature, 0f, 1f);
        if (t < 0.5f) return Rgb.Lerp(new Rgb(48, 88, 190), new Rgb(238, 232, 180), t * 2f);
        return Rgb.Lerp(new Rgb(238, 232, 180), new Rgb(190, 46, 40), (t - 0.5f) * 2f);
    }

    private static Rgb MoistureRamp(in WorldTile tile)
    {
        float t = Math.Clamp(tile.Moisture, 0f, 1f);
        return Rgb.Lerp(new Rgb(206, 176, 116), new Rgb(24, 78, 128), t);
    }
}
