using System.Diagnostics;
using ProceduralWorld.Core.Noise;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.World;

public enum DungeonLayout { Rooms, Cave }

internal static class DungeonGenerator
{
    internal const int LayoutVersion = 28;

    internal static string Archetype(DungeonLayout layout) => layout switch
    {
        DungeonLayout.Rooms => "dungeon-rooms",
        DungeonLayout.Cave => "dungeon-cave",
        _ => throw new ArgumentOutOfRangeException(nameof(layout)),
    };

    internal static WorldGenerationResult Generate(WorldGenerationOptions options, DungeonLayout mode,
        IProgress<WorldGenerationProgress>? progress, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var timings = new List<GenerationPassTiming>();
        var versions = new List<GenerationPassVersion>();
        int width = options.Width, height = options.Height;
        var scale = options.GetWorldScale(width, height);
        var profile = options.GetGameplayProfile()!;
        options = options with { Gameplay = profile };
        float routeRadius = Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f;
        int corridor = (int)MathF.Ceiling((routeRadius + profile.PlayerRadius) / scale.TileSize);
        int roomRadius = Math.Max(corridor + 3, (int)MathF.Ceiling((profile.ArenaRadius + profile.PlayerRadius) / scale.TileSize) + 2);
        int roomWidth = width / 3, roomHeight = height / 2;
        if (Math.Min(roomWidth, roomHeight) < roomRadius * 2 + 6)
            throw new GameplayGenerationException("Dungeon sectors need room for the floor, walls and configured actor clearance.");
        var random = new SplitMix64(WorldSeedStreams.Stream(options, Archetype(mode), unchecked((uint)options.Seed) ^ 0x44554E47454F4EUL));
        bool[] floor = new bool[width * height];
        var cells = new TilePosition[6];
        var tiles = new WorldTile[floor.Length];
        var map = new WorldMap(options, tiles, generatorVersion: WorldGenerator.VersionFor(options), gameplayLayoutVersion: LayoutVersion);
        GameplayWorld gameplay = null!;
        Time(Archetype(mode), Carve);
        Time("dungeon traversal and encounters", Assemble);
        return new WorldGenerationResult(map, timings, clock.Elapsed, 1, gameplay, generationPasses: versions);

        void Carve()
        {
            if (mode == DungeonLayout.Cave)
            {
                for (int y = 2; y < height - 2; y++)
                {
                    token.ThrowIfCancellationRequested();
                    for (int x = 2; x < width - 2; x++)
                        floor[map.Index(x, y)] = random.NextUInt() % 100 < 46;
                }
                var next = new bool[floor.Length];
                for (int iteration = 0; iteration < 5; iteration++)
                {
                    for (int y = 2; y < height - 2; y++)
                    {
                        token.ThrowIfCancellationRequested();
                        for (int x = 2; x < width - 2; x++)
                        {
                            int neighbors = 0;
                            for (int dy = -1; dy <= 1; dy++)
                                for (int dx = -1; dx <= 1; dx++)
                                    if ((dx != 0 || dy != 0) && floor[map.Index(x + dx, y + dy)]) neighbors++;
                            next[map.Index(x, y)] = neighbors >= 5 || neighbors == 4 && floor[map.Index(x, y)];
                        }
                    }
                    (floor, next) = (next, floor);
                }
            }

            for (int i = 0; i < cells.Length; i++)
            {
                int column = i < 3 ? i : 5 - i;
                int row = i / 3;
                var center = new TilePosition(column * roomWidth + roomWidth / 2 + (int)(random.NextUInt() % 3) - 1,
                    row * roomHeight + roomHeight / 2 + (int)(random.NextUInt() % 3) - 1);
                cells[i] = center;
                Paint(center, roomRadius, mode == DungeonLayout.Cave);
                if (i == 0) continue;
                var previous = cells[i - 1];
                var corner = random.NextUInt() % 2 == 0 ? new TilePosition(previous.X, center.Y) : new TilePosition(center.X, previous.Y);
                Dig(previous, corner);
                Dig(corner, center);
            }
            var reachable = new bool[floor.Length];
            var frontier = new Queue<TilePosition>();
            Visit(cells[0].X, cells[0].Y);
            while (frontier.TryDequeue(out var tile))
            {
                token.ThrowIfCancellationRequested();
                Visit(tile.X - 1, tile.Y);
                Visit(tile.X + 1, tile.Y);
                Visit(tile.X, tile.Y - 1);
                Visit(tile.X, tile.Y + 1);
            }
            for (int y = 0; y < height; y++)
            {
                token.ThrowIfCancellationRequested();
                for (int x = 0; x < width; x++)
                {
                    int index = map.Index(x, y);
                    float from = MathF.Sqrt(CrossingPlanner.SquaredDistance(cells[0], new(x, y)));
                    float to = MathF.Sqrt(CrossingPlanner.SquaredDistance(cells[^1], new(x, y)));
                    float danger = .08f + .82f * from / (from + to);
                    bool clear = reachable[index];
                    tiles[index] = new WorldTile(clear ? BiomeId.RuinCourt : BiomeId.DungeonWall,
                        clear ? .52f : .66f, .4f, mode == DungeonLayout.Cave ? .7f : .45f, 0, 0, 0, danger);
                }
            }

            void Visit(int x, int y)
            {
                if (!map.InBounds(x, y)) return;
                int index = map.Index(x, y);
                if (!floor[index] || reachable[index]) return;
                reachable[index] = true;
                frontier.Enqueue(new(x, y));
            }
            void Dig(TilePosition first, TilePosition last)
            {
                int dx = Math.Sign(last.X - first.X), dy = Math.Sign(last.Y - first.Y);
                do
                {
                    Paint(first, corridor, mode == DungeonLayout.Cave);
                    if (first == last) break;
                    first = new(first.X + dx, first.Y + dy);
                } while (true);
            }
            void Paint(TilePosition center, int radius, bool rounded)
            {
                for (int y = Math.Max(2, center.Y - radius); y <= Math.Min(height - 3, center.Y + radius); y++)
                    for (int x = Math.Max(2, center.X - radius); x <= Math.Min(width - 3, center.X + radius); x++)
                        if (!rounded || CrossingPlanner.SquaredDistance(center, new(x, y)) <= radius * radius)
                            floor[map.Index(x, y)] = true;
            }
        }

        void Assemble()
        {
            var entry = cells[0];
            var arena = cells[^1];
            var traversal = TraversalPlanner.Build(map, profile, token);
            var regions = RegionPlanner.Build(traversal, entry, token);
            var route = RoutePlanner.Find(traversal, entry, arena, routeRadius, cancellationToken: token)
                ?? throw new GameplayGenerationException("The dungeon entrance must lead to its final chamber.");
            route = route with { Name = "Final chamber approach" };
            var landmark = new WorldLandmark("Final chamber", arena, profile.ArenaRadius, [arena])
            {
                Id = WorldFeatureIdentity.Landmark(arena), TargetDanger = .9f,
            };
            var reservations = new GameplayReservation[map.TileCount];
            foreach (int index in CorridorRasterizer.ExpandSquares(map, route.Tiles, corridor, token))
                reservations[index] = GameplayReservation.PrimaryRoute | GameplayReservation.NoSpawn;
            foreach (int index in CorridorRasterizer.ExpandSquares(map, [entry], corridor, token))
                reservations[index] |= GameplayReservation.Starter | GameplayReservation.NoSpawn;
            foreach (int index in CorridorRasterizer.ExpandSquares(map, [arena], (int)(profile.ArenaRadius / scale.TileSize), token))
                reservations[index] = (reservations[index] | GameplayReservation.Arena) & ~GameplayReservation.NoSpawn;
            var encounters = EncounterPlanner.Build(regions, reservations, [landmark], [], token);
            if (encounters.Length == 0) throw new GameplayGenerationException("The final chamber needs an encounter spawn.");

            var boulder = ObstacleCatalogue.BuiltIn["mossy-boulder"];
            var candidates = cells.Skip(1).Take(cells.Length - 2)
                .SelectMany(center => new[] { new TilePosition(center.X - roomRadius / 2, center.Y + roomRadius / 2),
                    new TilePosition(center.X + roomRadius / 2, center.Y - roomRadius / 2) })
                .Where(point => traversal.CanOccupy(point.X, point.Y, ObstaclePlacement.MinimumGap(traversal)))
                .Select(point => new ObstacleCandidate("dungeon-cover", 0, point.X, point.Y, boulder,
                    (point.X + .5f) * scale.TileSize, (point.Y + .5f) * scale.TileSize, 1, 0, 0, 3)).ToArray();
            var protectedTiles = ObstacleProtection.Build(regions, reservations, [route], null, [landmark], [], encounters, token);
            var cover = ObstaclePlacement.Place(regions, protectedTiles, candidates, [entry, arena], token);
            traversal = TraversalPlanner.BuildWithObstacles(map, profile, cover.Collision, token);
            var finalRegions = RegionPlanner.RebuildAfterObstacles(regions, traversal, entry, token);
            var quality = new GameplayQualityReport(finalRegions.Connectivity.WalkableTiles, finalRegions.Regions.Sum(region => region.TileCount),
                finalRegions.Connectivity.Areas.Count - 1, finalRegions.Regions.Count, 0,
                route.Tiles.Min(tile => traversal.ClearanceAt(tile.X, tile.Y)), traversal.ClearanceAt(arena.X, arena.Y),
                map[entry.X, entry.Y].Danger, ProgressionLandmarks: 1, EndgameDanger: landmark.TargetDanger, MainRouteLength: route.Length,
                EncounterLocations: encounters.Length, SpawnPoints: encounters.Sum(encounter => encounter.SpawnPoints.Count), CoastalLandings: 0);
            gameplay = new GameplayWorld(finalRegions, entry, landmark, [route], [], reservations, quality,
                encounters: encounters, collision: cover.Collision, obstacles: cover.Obstacles);
            ObstacleValidation.Validate(regions, gameplay, token);
        }

        void Time(string name, Action execute)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new(name, timings.Count, 2));
            long from = clock.ElapsedMilliseconds;
            execute();
            timings.Add(new(name, clock.ElapsedMilliseconds - from));
            versions.Add(new(name, 1));
            progress?.Report(new(name, timings.Count, 2));
        }
    }
}
