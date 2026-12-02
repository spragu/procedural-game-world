using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.World;

internal static class TerraceTerrain
{
    internal static void Apply(WorldMap map, WorldTile[] tiles, CliffTerraces options, CancellationToken cancellationToken,
        ReadOnlySpan<GameplayReservation> protectedTiles = default)
    {
        float step = options.StepHeight / options.ElevationScale;
        float sea = map.Options.SeaLevel;
        for (int y = 0; y < map.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < map.Width; x++)
            {
                int index = map.Index(x, y);
                var tile = tiles[index];
                if (!protectedTiles.IsEmpty && protectedTiles[index] != GameplayReservation.None) continue;
                if (!CliffTerraces.IsTerraceBiome(tile.Biome) || tile.Elevation <= sea) continue;
                float terrace = sea + (MathF.Floor((tile.Elevation - sea) / step) + .5f) * step;
                tiles[index] = CrossingPlanner.Surface(tile, tile.Biome, elevation: MathF.Min(1, terrace));
            }
        }
        for (int y = 0; y < map.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < map.Width; x++)
            {
                var tile = map[x, y];
                float horizontal = (map.Clamped(x + 1, y).Elevation - map.Clamped(x - 1, y).Elevation) * .5f;
                float vertical = (map.Clamped(x, y + 1).Elevation - map.Clamped(x, y - 1).Elevation) * .5f;
                float slope = MathF.Sqrt(horizontal * horizontal + vertical * vertical);
                tiles[map.Index(x, y)] = CrossingPlanner.Surface(tile, tile.Biome, slope: slope);
            }
        }
    }
}
