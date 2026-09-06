namespace ProceduralWorld.Core.World.Gameplay;

public sealed record WorldCrossing(int Id, TilePosition From, TilePosition To, TilePosition Center, float Width);

internal static class CrossingPlanner
{
    public static List<WorldCrossing> Build(
        WorldMap terrain, WorldTile[] tiles, GameplayProfile profile, CancellationToken cancellationToken)
    {
        var scale = profile.GetScale(terrain);
        int halfWidth = (int)MathF.Ceiling(profile.MinimumRouteWidth / (2f * scale.TileSize) + 0.5f);
        int maxSpan = Math.Max(2, (int)MathF.Ceiling(16f / scale.TileSize));
        int padding = halfWidth + 1;
        int spacing = Math.Max(8, (int)MathF.Ceiling(64f / scale.TileSize));
        var candidates = new List<(TilePosition From, TilePosition To, TilePosition Center, bool Horizontal)>();
        for (int row = padding; row < terrain.Height - padding; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int column = padding; column < terrain.Width - padding; column++)
            {
                if (terrain[column, row].Biome != BiomeId.River) continue;
                TryCandidate(column, row, horizontal: true);
                TryCandidate(column, row, horizontal: false);
            }
        }

        var crossings = new List<WorldCrossing>();
        foreach (var candidate in candidates.OrderBy(candidate =>
                     Math.Abs(candidate.From.X - candidate.To.X) + Math.Abs(candidate.From.Y - candidate.To.Y))
                 .ThenBy(candidate => candidate.Center.Y).ThenBy(candidate => candidate.Center.X))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (crossings.Count == 6) break;
            if (crossings.Any(crossing =>
                SquaredDistance(candidate.Center, crossing.Center) < (long)spacing * spacing)) continue;

            int minX = candidate.Horizontal ? candidate.From.X : candidate.Center.X - halfWidth;
            int maxX = candidate.Horizontal ? candidate.To.X : candidate.Center.X + halfWidth;
            int minY = candidate.Horizontal ? candidate.Center.Y - halfWidth : candidate.From.Y;
            int maxY = candidate.Horizontal ? candidate.Center.Y + halfWidth : candidate.To.Y;
            for (int row = minY; row <= maxY; row++)
            {
                for (int column = minX; column <= maxX; column++)
                {
                    int index = terrain.Index(column, row);
                    var tile = tiles[index];
                    var biome = tile.Biome == BiomeId.River ? BiomeId.RiverBridge : BiomeId.AncientRoad;
                    tiles[index] = Surface(tile, biome);
                }
            }
            crossings.Add(new WorldCrossing(crossings.Count + 1, candidate.From, candidate.To, candidate.Center,
                (halfWidth * 2 + 1) * scale.TileSize));
        }

        return crossings;

        void TryCandidate(int column, int row, bool horizontal)
        {
            if (candidates.Count >= 4096) return;
            int deltaX = horizontal ? 1 : 0;
            int deltaY = horizontal ? 0 : 1;
            int before = Bank(-1);
            int after = Bank(1);
            if (before == 0 || after == 0 || before + after > maxSpan + 1) return;
            var from = new TilePosition(column - (before + padding) * deltaX, row - (before + padding) * deltaY);
            var to = new TilePosition(column + (after + padding) * deltaX, row + (after + padding) * deltaY);
            int minX = horizontal ? from.X : column - halfWidth;
            int maxX = horizontal ? to.X : column + halfWidth;
            int minY = horizontal ? row - halfWidth : from.Y;
            int maxY = horizontal ? row + halfWidth : to.Y;
            if (!terrain.InBounds(minX, minY) || !terrain.InBounds(maxX, maxY)) return;
            for (int footprintY = minY; footprintY <= maxY; footprintY++)
            {
                for (int footprintX = minX; footprintX <= maxX; footprintX++)
                {
                    var biome = terrain[footprintX, footprintY].Biome;
                    if (biome != BiomeId.River && !Biomes.Get(biome).IsPassable) return;
                    bool landing = horizontal
                        ? footprintX < column - before || footprintX > column + after
                        : footprintY < row - before || footprintY > row + after;
                    if (landing && biome == BiomeId.River) return;
                }
            }
            candidates.Add((from, to, new(column, row), horizontal));

            int Bank(int sign)
            {
                for (int step = 1; step <= maxSpan; step++)
                {
                    if (!terrain.TryGet(column + sign * step * deltaX, row + sign * step * deltaY, out var tile)) return 0;
                    if (tile.Biome == BiomeId.River) continue;
                    return Biomes.Get(tile.Biome).IsPassable ? step : 0;
                }
                return 0;
            }
        }
    }

    internal static WorldTile Surface(WorldTile tile, BiomeId biome, float? elevation = null, float? danger = null, float? slope = null) =>
        new(biome, elevation ?? tile.Elevation, tile.Temperature, tile.Moisture, tile.ShoreDistance,
            tile.RiverFlow, slope ?? tile.Slope, danger ?? tile.Danger);

    internal static long SquaredDistance(TilePosition first, TilePosition second)
    {
        long deltaX = first.X - second.X;
        long deltaY = first.Y - second.Y;
        return deltaX * deltaX + deltaY * deltaY;
    }
}