using System.Diagnostics;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.World;

internal static class WorldPhasePass
{
    internal static WorldGenerationResult Apply(WorldGenerationResult result, int phase, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var original = result.Map;
        var gameplay = result.Gameplay;
        var center = gameplay?.Landmark.Center ?? new TilePosition(original.Width / 2, original.Height / 2);
        var tiles = original.Tiles.ToArray();
        double radius = Math.Min(original.Width, original.Height) * phase / 16.0;
        double radiusSquared = radius * radius;
        const BiomeId blight = BiomeId.Blightlands;
        float targetSpeed = result.TraversalRules.Multiplier(blight);

        for (int y = Math.Max(0, center.Y - (int)radius); y <= Math.Min(original.Height - 1, center.Y + (int)radius); y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = Math.Max(0, center.X - (int)radius); x <= Math.Min(original.Width - 1, center.X + (int)radius); x++)
            {
                int index = original.Index(x, y);
                var biome = tiles[index].Biome;
                int dx = x - center.X, dy = y - center.Y;
                if (dx * dx + dy * dy > radiusSquared || !CanSpreadInto(biome) ||
                    result.TraversalRules.Multiplier(biome) != targetSpeed ||
                    gameplay is not null && (gameplay.ReservationAt(x, y) != GameplayReservation.None ||
                        gameplay.CollisionAt(x, y) != WorldTileCollision.None))
                    continue;
                tiles[index] = tiles[index].WithBiome(blight);
            }
        }

        var terrain = new WorldMap(original.Options, tiles, original.GeneratorVersion, original.FingerprintFormatVersion,
            original.GameplayLayoutVersion, original.Scale);
        if (gameplay is not null)
        {
            // Compatible replacement biomes keep clearance, region ownership, construction and activity anchors fixed.
            var traversal = new TraversalMap(terrain, gameplay.Profile, gameplay.Traversal.Scale,
                gameplay.Traversal.ClearanceSteps.ToArray(), gameplay.Traversal.Rules);
            var previous = gameplay.Regions;
            var regions = new RegionMap(traversal, previous.Connectivity, previous.PlayableAreaId,
                previous.Labels.ToArray(), previous.Regions.ToList());
            gameplay = new GameplayWorld(regions, gameplay.Entry, gameplay.Landmark, gameplay.Routes.ToArray(),
                gameplay.Crossings.ToList(), gameplay.Reservations.ToArray(), gameplay.Quality, gameplay.Landmarks.ToArray(),
                gameplay.Sites.ToArray(), gameplay.Encounters.ToArray(), gameplay.RoadNetwork,
                gameplay.Collision.IsEmpty ? null : gameplay.Collision.ToArray(), gameplay.Obstacles.ToArray());
        }

        clock.Stop();
        string pass = FormattableString.Invariant($"world phase: blight {phase}");
        return new WorldGenerationResult(terrain, [.. result.Timings, new(pass, clock.ElapsedMilliseconds)],
            result.Elapsed + clock.Elapsed, result.MaxDegreeOfParallelism, gameplay, result.Hydrology,
            [.. result.GenerationPasses ?? [], new(pass, 1)], result.TraversalRules)
        {
            GameplayConstructionTimings = result.GameplayConstructionTimings,
        };
    }

    private static bool CanSpreadInto(BiomeId biome) => biome is BiomeId.Grassland or BiomeId.Savanna or BiomeId.Shrubland
        or BiomeId.TemperateForest or BiomeId.Rainforest or BiomeId.BorealForest or BiomeId.Desert or BiomeId.Tundra
        or BiomeId.AshWaste or BiomeId.Volcanic;
}
