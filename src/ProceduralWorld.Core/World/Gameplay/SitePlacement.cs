namespace ProceduralWorld.Core.World.Gameplay;

internal static class SitePlacement
{
    public static bool CanPlace(
        RegionMap regions,
        ReadOnlySpan<GameplayReservation> reservations,
        TilePosition center,
        float radius,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(regions);
        return CheckFootprint(regions, reservations, center, radius, radius + regions.Traversal.Profile.PlayerRadius,
            (GameplayReservation)ushort.MaxValue, requiresBuildableLand: true, cancellationToken);
    }

    public static bool CanSpawn(
        RegionMap regions, ReadOnlySpan<GameplayReservation> reservations, TilePosition center, float actorRadius, CancellationToken cancellationToken = default)
        => CheckFootprint(regions, reservations, center, actorRadius, actorRadius, GameplayReservation.NoSpawn,
            requiresBuildableLand: false, cancellationToken);

    private static bool CheckFootprint(
        RegionMap regions, ReadOnlySpan<GameplayReservation> reservations, TilePosition center, float radius, float clearanceRadius,
        GameplayReservation prohibited, bool requiresBuildableLand, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(regions);
        var traversal = regions.Traversal;
        var terrain = traversal.Terrain;
        if (reservations.Length != terrain.TileCount) throw new ArgumentException("Reservation dimensions do not match the terrain.", nameof(reservations));
        if (!float.IsFinite(radius) || radius <= 0f) throw new ArgumentOutOfRangeException(nameof(radius));
        cancellationToken.ThrowIfCancellationRequested();

        ushort regionId = regions.RegionAt(center.X, center.Y);
        if (regionId == 0 || !traversal.CanOccupy(center.X, center.Y, clearanceRadius)) return false;
        float tileSize = traversal.Scale.TileSize;
        int cells = (int)MathF.Ceiling(radius / tileSize + 0.5f);
        float squaredRadius = radius * radius;
        for (int row = Math.Max(0, center.Y - cells); row <= Math.Min(terrain.Height - 1, center.Y + cells); row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int column = Math.Max(0, center.X - cells); column <= Math.Min(terrain.Width - 1, center.X + cells); column++)
            {
                float nearestX = Math.Max(0f, Math.Abs(column - center.X) * tileSize - tileSize * 0.5f);
                float nearestY = Math.Max(0f, Math.Abs(row - center.Y) * tileSize - tileSize * 0.5f);
                if (nearestX * nearestX + nearestY * nearestY > squaredRadius) continue;
                int index = row * terrain.Width + column;
                if (regions.RegionAt(column, row) != regionId || (reservations[index] & prohibited) != 0 ||
                    requiresBuildableLand && !traversal.Rules.AllowsSiteOrLanding(terrain.Tiles[index].Biome)) return false;
            }
        }
        return true;
    }
}
