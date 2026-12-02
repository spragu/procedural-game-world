namespace ProceduralWorld.Core.World.Gameplay;

[Flags]
public enum WorldObstacleLayers : byte
{
    None = 0,
    Low = 1,
    Concealment = 2,
    Hazards = 4,
    SignatureBiomes = 8,
}
