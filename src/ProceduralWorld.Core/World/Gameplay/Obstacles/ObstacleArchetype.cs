namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal enum ObstacleCollision
{
    Solid,
    Low,
    Concealment,
    Hazard,
    Cosmetic,
}

internal enum ObstacleHeight
{
    Ground,
    Low,
    Tall,
}

internal enum ObstacleRotation
{
    Fixed,
    QuarterTurns,
    Free,
}

internal enum ObstacleFootprintShape
{
    Circle,
    Rectangle,
}

internal readonly record struct ObstacleFootprint(ObstacleFootprintShape Shape, float Width, float Depth);

internal sealed record ObstacleArchetype(
    string Id,
    ObstacleFootprint Footprint,
    ObstacleCollision Collision,
    ObstacleHeight Height,
    IReadOnlyList<string> Tags,
    int Variants,
    ObstacleRotation Rotation)
{
    internal string? TerrainEffectId { get; init; }
}
