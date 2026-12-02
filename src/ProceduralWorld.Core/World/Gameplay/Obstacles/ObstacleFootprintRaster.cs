namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class ObstacleFootprintRaster
{
    internal static ObstacleCandidate CandidateFor(WorldObstacle obstacle)
    {
        var structure = StructureCatalogue.BuiltIn.GetValueOrDefault(obstacle.ArchetypeId);
        var archetype = structure?.Archetype ?? ObstacleCatalogue.Find(obstacle.ArchetypeId)
            ?? throw new InvalidDataException($"Unknown obstacle '{obstacle.ArchetypeId}'.");
        return new ObstacleCandidate(obstacle.ArchetypeId, 0, 0, 0, archetype, obstacle.WorldX, obstacle.WorldY,
            obstacle.Scale, obstacle.Variant, obstacle.RotationDegrees, 0) { Structure = structure };
    }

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
