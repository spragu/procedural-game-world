namespace ProceduralWorld.Core.World.Gameplay;

[Flags]
public enum WorldTileCollision : byte
{
    None = 0,
    BlocksWalking = 1,
    BlocksBullets = 2,
    BlocksSight = 4,
}

public sealed record WorldObstacle(string ArchetypeId, float WorldX, float WorldY, float Scale, int Variant,
    float RotationDegrees, WorldTileCollision Collision);
