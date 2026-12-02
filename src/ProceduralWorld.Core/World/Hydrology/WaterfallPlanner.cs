using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.World.Hydrology;

internal static class WaterfallPlanner
{
    private static readonly TilePosition[] ChannelDirections = [new(0, -1), new(-1, 0), new(1, 0), new(0, 1)];

    internal static IReadOnlyList<WorldWaterfall> Find(WorldMap map, CancellationToken token)
    {
        if (map.Options.Terraces is not { } terraces) return [];
        var drops = new List<WorldWaterfall>();
        var crests = new HashSet<TilePosition>();
        for (int y = 0; y < map.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < map.Width; x++)
            {
                var tile = map[x, y];
                if (!Channel(tile.Biome)) continue;
                var crest = new TilePosition(x, y);
                float largestDrop = terraces.StepHeight / 2;
                TilePosition pool = default;
                bool found = false;
                foreach (var step in ChannelDirections)
                {
                    var next = new TilePosition(x + step.X, y + step.Y);
                    if (!map.InBounds(next.X, next.Y)) continue;
                    var below = map[next.X, next.Y];
                    float drop = (tile.Elevation - below.Elevation) * terraces.ElevationScale;
                    if (!Channel(below.Biome) || drop < largestDrop || below.RiverFlow + .025f < tile.RiverFlow ||
                        !HasCliffBank(crest, step) && !HasCliffBank(next, step))
                        continue;
                    pool = next;
                    largestDrop = drop;
                    found = true;
                }
                if (!found || crests.Contains(pool) || ChannelDirections.Any(step => crests.Contains(new(x + step.X, y + step.Y))))
                    continue;
                drops.Add(new WorldWaterfall(crest, pool, largestDrop));
                crests.Add(crest);
            }
        }
        return drops.AsReadOnly();

        bool HasCliffBank(TilePosition point, TilePosition step) =>
            map.IsCliff(point.X + step.Y, point.Y - step.X) || map.IsCliff(point.X - step.Y, point.Y + step.X);
    }

    private static bool Channel(BiomeId biome) => biome is BiomeId.River or BiomeId.Stream;
}
