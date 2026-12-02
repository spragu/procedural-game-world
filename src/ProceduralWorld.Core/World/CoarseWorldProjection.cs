using System.Collections.ObjectModel;
using System.Diagnostics;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.World;

internal static class CoarseWorldProjection
{
    internal static WorldGenerationResult Generate(WorldGenerationOptions options, WorldGenerationExecutionOptions execution,
        IProgress<WorldGenerationProgress>? progress, CancellationToken cancellationToken)
    {
        var scale = options.GetWorldScale(options.Width, options.Height);
        var simulation = options with
        {
            Size = new WorldSize(scale.Width, scale.Height, WorldGenerationOptions.CoarseCellSize),
            UseCoarseSimulation = false,
        };
        var clock = Stopwatch.StartNew();
        var source = WorldGenerator.GenerateDetailed(simulation, execution,
            progress is null ? null : new ProjectionProgress(progress), cancellationToken);
        int factor = (int)MathF.Round(source.Map.Scale.TileSize / scale.TileSize);
        long startProjection = clock.ElapsedMilliseconds;
        progress?.Report(new("raster projection", source.Timings.Count, source.Timings.Count + 1));
        var map = new WorldMap(options, ExpandTerrain(source.Map, factor, cancellationToken),
            generatorVersion: WorldGenerator.VersionFor(options), gameplayLayoutVersion: source.Map.GameplayLayoutVersion);
        var gameplay = source.Gameplay is { } layout ? ProjectGameplay(layout, map, factor, cancellationToken) : null;
        var hydrology = source.Hydrology is { } water ? ProjectHydrology(water, factor) : null;
        var timings = source.Timings.ToList();
        timings.Add(new("raster projection", clock.ElapsedMilliseconds - startProjection));
        var versions = source.GenerationPasses?.ToList() ?? [];
        versions.Add(new("raster projection", 1));
        progress?.Report(new("raster projection", timings.Count, timings.Count));
        return new WorldGenerationResult(map, timings, clock.Elapsed, source.MaxDegreeOfParallelism, gameplay, hydrology, versions)
        {
            GameplayConstructionTimings = source.GameplayConstructionTimings,
        };
    }

    private static WorldTile[] ExpandTerrain(WorldMap source, int factor, CancellationToken cancellationToken)
    {
        int width = source.Width * factor;
        var result = new WorldTile[source.TileCount * factor * factor];
        for (int y = 0; y < source.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var firstRow = result.AsSpan(y * factor * width, width);
            for (int x = 0; x < source.Width; x++)
            {
                var tile = source[x, y];
                firstRow.Slice(x * factor, factor).Fill(factor == 1 ? tile : new WorldTile(tile.Biome, tile.Elevation, tile.Temperature,
                    tile.Moisture, tile.ShoreDistance * factor, tile.RiverFlow, tile.Slope / factor, tile.Danger));
            }
            for (int offset = 1; offset < factor; offset++) firstRow.CopyTo(result.AsSpan((y * factor + offset) * width, width));
        }
        return result;
    }

    private static GameplayWorld ProjectGameplay(GameplayWorld source, WorldMap map, int factor, CancellationToken cancellationToken)
    {
        var labels = new ushort[map.TileCount];
        var reservations = new GameplayReservation[map.TileCount];
        for (int y = 0; y < map.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < map.Width; x++)
            {
                int index = map.Index(x, y);
                labels[index] = source.Regions.RegionAt(x / factor, y / factor);
                reservations[index] = source.ReservationAt(x / factor, y / factor);
            }
        }
        var origins = source.Regions.Regions.Select(region => region with
        {
            Anchor = Project(region.Anchor, factor),
            Province = region.Province is { } province ? province with
            {
                Enclaves = province.Enclaves.Select(enclave => enclave with
                {
                    Center = Project(enclave.Center, factor),
                    TileCount = enclave.TileCount * factor * factor,
                }).ToArray(),
            } : null,
        }).ToArray();
        var entry = Project(source.Entry, factor);
        var obstacles = source.Obstacles.ToArray();
        var collision = obstacles.Length == 0 ? null : RasterizeObjects(obstacles, map, cancellationToken);
        var traversal = TraversalPlanner.BuildWithObstacles(map, source.Profile, collision, cancellationToken);
        var regions = RegionPlanner.Project(traversal, entry, labels, origins, cancellationToken);
        var sockets = new Dictionary<TilePosition, TilePosition>();
        var occupiedSockets = new HashSet<TilePosition>();
        foreach (var encounter in source.Encounters.OrderByDescending(encounter => encounter.ActorRadius))
            foreach (var spawn in encounter.SpawnPoints)
                if (!sockets.ContainsKey(spawn))
                {
                    var socket = FindSpawn(spawn, encounter.ActorRadius);
                    sockets.Add(spawn, socket);
                    occupiedSockets.Add(socket);
                }
        var landmarks = source.Landmarks.Select(landmark => landmark with
        {
            Center = Project(landmark.Center, factor), Entrances = Project(landmark.Entrances, factor),
            Template = Project(landmark.Template, factor, sockets),
        }).ToArray();
        var sites = source.Sites.Select(site => site with
        {
            Center = Project(site.Center, factor), Arrival = Project(site.Arrival, factor), Template = Project(site.Template, factor, sockets),
        }).ToArray();
        var encounters = source.Encounters.Select(encounter => encounter with
        {
            Center = Project(encounter.Center, factor), Entrances = Project(encounter.Entrances, factor),
            SpawnPoints = Array.AsReadOnly(encounter.SpawnPoints.Select(spawn => sockets[spawn]).ToArray()),
        }).ToArray();
        var crossings = source.Crossings.Select(crossing => crossing with
        {
            From = Project(crossing.From, factor), To = Project(crossing.To, factor), Center = Project(crossing.Center, factor),
        }).ToList();
        var routes = source.Routes.Select(route => Project(route, factor)).ToArray();
        var roadNetwork = source.RoadNetwork is { } original ? Project(original, regions, factor) : null;
        var court = landmarks[^1];
        var quality = source.Quality with
        {
            WalkableTiles = regions.Connectivity.WalkableTiles,
            PlayableTiles = regions.Regions.Sum(region => region.TileCount),
            DisconnectedAreas = regions.Connectivity.Areas.Count - 1,
            MinimumRouteClearance = routes.SelectMany(route => route.Tiles).Min(position => traversal.ClearanceAt(position.X, position.Y)),
            ArenaClearance = traversal.ClearanceAt(court.Center.X, court.Center.Y),
            CrossingSpacing = CrossingSpacingReport.Measure(map, map.Scale.TileSize, cancellationToken),
        };
        var projected = new GameplayWorld(regions, entry, court, routes, crossings, reservations, quality, landmarks, sites,
            encounters, roadNetwork, collision, obstacles);
        ValidateProjection(projected, collision is not null, cancellationToken);
        return projected;

        TilePosition FindSpawn(TilePosition sourcePosition, float radius)
        {
            var preferred = Project(sourcePosition, factor);
            const GameplayReservation activity = GameplayReservation.Arena | GameplayReservation.OptionalSite;
            var scope = source.ReservationAt(sourcePosition.X, sourcePosition.Y) & activity;
            ushort region = source.Regions.RegionAt(sourcePosition.X, sourcePosition.Y);
            if (Fits(preferred)) return preferred;
            int reach = factor * 2;
            var target = preferred;
            long best = long.MaxValue;
            for (int y = Math.Max(0, preferred.Y - reach); y <= Math.Min(map.Height - 1, preferred.Y + reach); y++)
                for (int x = Math.Max(0, preferred.X - reach); x <= Math.Min(map.Width - 1, preferred.X + reach); x++)
                {
                    var candidate = new TilePosition(x, y);
                    long distance = CrossingPlanner.SquaredDistance(candidate, preferred);
                    if (distance >= best || !Fits(candidate)) continue;
                    (target, best) = (candidate, distance);
                }
            if (best == long.MaxValue) throw new GameplayGenerationException($"No gameplay tile preserves coarse spawn {sourcePosition}.");
            return target;

            bool Fits(TilePosition cell) => !occupiedSockets.Contains(cell) && regions.RegionAt(cell.X, cell.Y) == region &&
                (reservations[map.Index(cell.X, cell.Y)] & activity) == scope &&
                SitePlacement.CanSpawn(regions, reservations, cell, radius, cancellationToken);
        }
    }

    private static void ValidateProjection(GameplayWorld world, bool hasCollision, CancellationToken cancellationToken)
    {
        var traversal = world.Traversal;
        if (hasCollision)
        {
            var natural = TraversalPlanner.Build(world.Terrain, world.Profile, cancellationToken);
            var radii = new[] { world.Profile.PlayerRadius, .35f, 1f }
                .DistinctBy(radius => (int)MathF.Ceiling(radius / traversal.Scale.TileSize + .5f));
            foreach (float radius in radii)
            {
                var before = ConnectivityMap.Build(natural, radius, cancellationToken);
                var after = radius == world.Profile.PlayerRadius ? world.Regions.Connectivity : ConnectivityMap.Build(traversal, radius, cancellationToken);
                ObstacleValidation.ValidateReachability(before, after, traversal, world.Entry, radius, cancellationToken);
            }
        }
        ObstacleValidation.Validate(world.Regions, world, cancellationToken);
        float exitRadius = world.Profile.ArenaExitWidth / 2f;
        foreach (var landmark in world.Landmarks)
        {
            float clearance = landmark.Template is null ? landmark.Radius + world.Profile.PlayerRadius : exitRadius;
            if (!traversal.CanOccupy(landmark.Center.X, landmark.Center.Y, clearance) ||
                landmark.Entrances.Concat(landmark.Template?.Entrances ?? []).Any(exit => !traversal.CanOccupy(exit.X, exit.Y, exitRadius)))
                throw new GameplayGenerationException("A projected landmark failed arena or entrance clearance.");
        }
    }

    private static WorldTileCollision[] RasterizeObjects(IReadOnlyList<WorldObstacle> obstacles, WorldMap map, CancellationToken cancellationToken)
    {
        var collision = new WorldTileCollision[map.TileCount];
        var footprint = new List<int>();
        foreach (var obstacle in obstacles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = ObstacleFootprintRaster.CandidateFor(obstacle);
            if (!ObstacleFootprintRaster.Rasterize(candidate, map, map.Scale, footprint))
                throw new GameplayGenerationException($"Obstacle '{obstacle.ArchetypeId}' cannot be projected to gameplay tiles.");
            foreach (int tile in footprint) collision[tile] |= obstacle.Collision;
        }
        return collision;
    }

    private static WorldRoadNetwork Project(WorldRoadNetwork network, RegionMap regions, int factor)
    {
        return network with
        {
            Nodes = network.Nodes.Select(node => node with
            {
                Position = Project(node.Position, factor), RegionId = RegionOf(node.Position),
            }).ToArray(),
            Roads = network.Roads.Select(road => road with { Route = Project(road.Route, factor) }).ToArray(),
            Landings = network.Landings.Select(landing => landing with
            {
                Center = Project(landing.Center, factor), RegionId = RegionOf(landing.Center),
            }).ToArray(),
            RegionalLoop = Project(network.RegionalLoop, factor),
        };

        ushort RegionOf(TilePosition position)
        {
            var cell = Project(position, factor);
            return regions.RegionAt(cell.X, cell.Y);
        }
    }

    private static WorldRoute Project(WorldRoute route, int factor)
    {
        if (factor == 1 || route.Tiles.Count == 0) return route;
        var cells = new List<TilePosition>((route.Tiles.Count - 1) * factor + 1);
        var previous = Project(route.Tiles[0], factor);
        cells.Add(previous);
        for (int index = 1; index < route.Tiles.Count; index++)
        {
            var next = Project(route.Tiles[index], factor);
            int dx = (next.X - previous.X) / factor;
            int dy = (next.Y - previous.Y) / factor;
            for (int step = 1; step <= factor; step++) cells.Add(new(previous.X + step * dx, previous.Y + step * dy));
            previous = next;
        }
        return route with { Tiles = cells.AsReadOnly() };
    }

    private static WorldTemplatePlacement? Project(WorldTemplatePlacement? template, int factor,
        IReadOnlyDictionary<TilePosition, TilePosition> sockets) => template is null ? null : template with
    {
        Entrances = Project(template.Entrances, factor),
        SpawnSockets = Array.AsReadOnly(template.SpawnSockets.Select(position => sockets.GetValueOrDefault(position, Project(position, factor))).ToArray()),
    };

    private static WorldHydrology ProjectHydrology(WorldHydrology source, int factor) => source with
    {
        Headwaters = Project(source.Headwaters, factor), Mouths = Project(source.Mouths, factor),
        Confluences = Project(source.Confluences, factor),
        Lakes = source.Lakes.Select(lake => lake with
        {
            Anchor = Project(lake.Anchor, factor), Outlets = Project(lake.Outlets, factor), TileCount = lake.TileCount * factor * factor,
        }).ToArray(),
        OceanTiles = source.OceanTiles * factor * factor, RiverTiles = source.RiverTiles * factor * factor,
        LakeTiles = source.LakeTiles * factor * factor, LargestCatchmentTiles = source.LargestCatchmentTiles * factor * factor,
        StreamTiles = source.StreamTiles * factor * factor,
        Waterfalls = source.Waterfalls?.Select(fall => fall with
        {
            Crest = Project(fall.Crest, factor), Pool = Project(fall.Pool, factor),
        }).ToArray(),
    };

    private static ReadOnlyCollection<TilePosition> Project(IReadOnlyList<TilePosition> positions, int factor) =>
        Array.AsReadOnly(positions.Select(position => Project(position, factor)).ToArray());

    private static TilePosition Project(TilePosition position, int factor) => new(position.X * factor + factor / 2, position.Y * factor + factor / 2);

    private sealed class ProjectionProgress(IProgress<WorldGenerationProgress> target) : IProgress<WorldGenerationProgress>
    {
        public void Report(WorldGenerationProgress value) => target.Report(value with { TotalPasses = value.TotalPasses + 1 });
    }
}
