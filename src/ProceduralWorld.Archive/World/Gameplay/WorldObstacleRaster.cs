namespace ProceduralWorld.Core.World.Gameplay;

internal static class WorldObstacleRaster
{
    internal static bool Rasterize(float worldX, float worldZ, float objectScale, float rotation,
        bool circle, float width, float depth, WorldMap terrain, WorldScale scale, List<int> tiles)
    {
        tiles.Clear();
        float halfWidth = width * objectScale * 0.5f;
        float halfDepth = depth * objectScale * 0.5f;
        var (sin, cos) = circle ? (0f, 1f) : RectangleAxes(rotation);
        float absSin = MathF.Abs(sin);
        float absCos = MathF.Abs(cos);
        float extentX = halfWidth * absCos + halfDepth * absSin;
        float extentY = halfWidth * absSin + halfDepth * absCos;
        if (!float.IsFinite(extentX) || !float.IsFinite(extentY)) return false;
        float left = worldX - extentX;
        float right = worldX + extentX;
        float top = worldZ - extentY;
        float bottom = worldZ + extentY;
        if (left < 0f || top < 0f || right > scale.Width || bottom > scale.Height) return false;

        float tileSize = scale.TileSize;
        float tileHalf = tileSize * 0.5f;
        float tileProjection = tileHalf * (absSin + absCos);
        float radiusSquared = halfWidth * halfWidth;
        int endX = Math.Min(terrain.Width - 1, (int)(right / tileSize));
        int endY = Math.Min(terrain.Height - 1, (int)(bottom / tileSize));
        for (int y = (int)(top / tileSize); y <= endY; y++)
            for (int x = (int)(left / tileSize); x <= endX; x++)
            {
                float dx = (x + 0.5f) * tileSize - worldX;
                float dy = (y + 0.5f) * tileSize - worldZ;
                if (circle)
                {
                    float nearX = Math.Max(0f, MathF.Abs(dx) - tileHalf);
                    float nearY = Math.Max(0f, MathF.Abs(dy) - tileHalf);
                    if (nearX * nearX + nearY * nearY > radiusSquared) continue;
                }
                else if (MathF.Abs(dx * cos + dy * sin) > halfWidth + tileProjection ||
                         MathF.Abs(dy * cos - dx * sin) > halfDepth + tileProjection) continue;
                tiles.Add(terrain.Index(x, y));
            }
        return tiles.Count > 0;
    }

    private static (float Sin, float Cos) RectangleAxes(float rotation) => rotation switch
    {
        0f => (0f, 1f),
        90f => (1f, 0f),
        180f => (0f, -1f),
        270f => (-1f, 0f),
        _ => (MathF.Sin(rotation * (MathF.PI / 180f)), MathF.Cos(rotation * (MathF.PI / 180f))),
    };

    internal static bool RasterizeStructure(float worldX, float worldZ, float rotationDegrees, float cellSize,
        int columns, int rows, IReadOnlyList<TilePosition> occupiedCells, WorldMap terrain, WorldScale scale, List<int> tiles)
    {
        tiles.Clear();
        int rotation = (int)(rotationDegrees / 90f);
        float tileSize = scale.TileSize;
        float halfCell = cellSize * 0.5f;
        foreach (var cell in occupiedCells)
        {
            float dx = (cell.X + 0.5f - columns * 0.5f) * cellSize;
            float dy = (cell.Y + 0.5f - rows * 0.5f) * cellSize;
            (dx, dy) = rotation switch
            {
                1 => (-dy, dx),
                2 => (-dx, -dy),
                3 => (dy, -dx),
                _ => (dx, dy),
            };
            float centerX = worldX + dx;
            float centerY = worldZ + dy;
            if (centerX < halfCell || centerX + halfCell > scale.Width ||
                centerY < halfCell || centerY + halfCell > scale.Height) return false;

            // Map each half-open template cell to tile centers so adjacent open cells remain open.
            int startX = (int)MathF.Ceiling((centerX - halfCell) / tileSize - 0.5f);
            int startY = (int)MathF.Ceiling((centerY - halfCell) / tileSize - 0.5f);
            int endX = (int)MathF.Ceiling((centerX + halfCell) / tileSize - 0.5f);
            int endY = (int)MathF.Ceiling((centerY + halfCell) / tileSize - 0.5f);
            if (endX <= startX || endY <= startY) return false;
            for (int y = startY; y < endY; y++)
                for (int x = startX; x < endX; x++)
                    tiles.Add(terrain.Index(x, y));
        }
        return true;
    }
}
