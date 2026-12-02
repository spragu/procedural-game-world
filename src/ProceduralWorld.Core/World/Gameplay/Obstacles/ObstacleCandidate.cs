namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal sealed record ObstacleCandidate(string RuleId, int LayerIndex, int CellX, int CellY, ObstacleArchetype Archetype,
    float WorldX, float WorldY, float Scale, int Variant, float RotationDegrees, float MinimumSpacing)
{
    internal StructureTemplate? Structure { get; init; }
    internal bool OnWalkableWater { get; init; }
    internal bool Authored { get; init; }
}
