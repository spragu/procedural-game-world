namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal readonly record struct ScatterRange(float Minimum, float Maximum)
{
    internal bool Contains(float value) => value >= Minimum && value <= Maximum;
}

internal sealed record ScatterRule(string Id, IReadOnlyList<BiomeId> Biomes, RegionTheme? RegionTheme,
    ScatterRange Danger, IReadOnlyList<ScatterLayer> Layers);

internal abstract record ScatterLayer;

internal sealed record StructureScatterLayer(string StructureId, float Per10000SquareUnits) : ScatterLayer;

internal readonly record struct WeightedObstacle(ObstacleArchetype Archetype, float Weight);

internal sealed record ArchetypeScatterLayer(IReadOnlyList<WeightedObstacle> Archetypes, float MinimumSpacing,
    float PatchWavelength, float PatchCoverage, ScatterRange Slope, ScatterRange Moisture,
    ScatterRange DistanceToWater, ScatterRange DistanceToRoad) : ScatterLayer;
