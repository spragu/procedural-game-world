namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class ObstacleFootprintRaster
{
    internal static bool Rasterize(ObstacleCandidate candidate, WorldMap terrain, WorldScale scale, List<int> tiles)
    {
        tiles.Clear();
        if (candidate.Structure is { } structure) return RasterizeStructure(candidate, structure, terrain, scale, tiles);
        var footprint = candidate.Archetype.Footprint;
        float halfWidth = footprint.Width * candidate.Scale * 0.5f;
        float halfDepth = footprint.Depth * candidate.Scale * 0.5f;
        bool circle = footprint.Shape == ObstacleFootprintShape.Circle;
        var (sin, cos) = circle ? (0f, 1f) : RectangleAxes(candidate);
        float absSin = MathF.Abs(sin);
        float absCos = MathF.Abs(cos);
        float extentX = halfWidth * absCos + halfDepth * absSin;
        float extentY = halfWidth * absSin + halfDepth * absCos;
        float left = candidate.WorldX - extentX;
        float right = candidate.WorldX + extentX;
        float top = candidate.WorldY - extentY;
        float bottom = candidate.WorldY + extentY;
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
                float dx = (x + 0.5f) * tileSize - candidate.WorldX;
                float dy = (y + 0.5f) * tileSize - candidate.WorldY;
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

    private static (float Sin, float Cos) RectangleAxes(ObstacleCandidate candidate) => candidate.RotationDegrees switch
    {
        0f => (0f, 1f),
        90f => (1f, 0f),
        180f => (0f, -1f),
        270f => (-1f, 0f),
        _ => MathF.SinCos(candidate.RotationDegrees * (MathF.PI / 180f)),
    };

    private static bool RasterizeStructure(ObstacleCandidate candidate, StructureTemplate structure, WorldMap terrain,
        WorldScale scale, List<int> tiles)
    {
        int rotation = (int)(candidate.RotationDegrees / 90f);
        float tileSize = scale.TileSize;
        float halfCell = structure.CellSize * 0.5f;
        foreach (var cell in structure.OccupiedCells)
        {
            float dx = (cell.X + 0.5f - structure.Width * 0.5f) * structure.CellSize;
            float dy = (cell.Y + 0.5f - structure.Height * 0.5f) * structure.CellSize;
            (dx, dy) = rotation switch
            {
                1 => (-dy, dx),
                2 => (-dx, -dy),
                3 => (dy, -dx),
                _ => (dx, dy),
            };
            float centerX = candidate.WorldX + dx;
            float centerY = candidate.WorldY + dy;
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
