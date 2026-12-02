namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class ObstacleFootprintRaster
{
    internal static bool Rasterize(ObstacleCandidate candidate, WorldMap terrain, WorldScale scale, List<int> tiles)
    {
        if (candidate.Structure is { } structure)
            return WorldObstacleRaster.RasterizeStructure(candidate.WorldX, candidate.WorldY, candidate.RotationDegrees,
                structure.CellSize, structure.Width, structure.Height, structure.OccupiedCells, terrain, scale, tiles);

        var footprint = candidate.Archetype.Footprint;
        return WorldObstacleRaster.Rasterize(candidate.WorldX, candidate.WorldY, candidate.Scale, candidate.RotationDegrees,
            footprint.Shape == ObstacleFootprintShape.Circle, footprint.Width, footprint.Depth, terrain, scale, tiles);
    }
}
