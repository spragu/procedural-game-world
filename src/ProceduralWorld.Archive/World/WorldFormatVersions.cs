namespace ProceduralWorld.Core.World;

internal static class WorldFormatVersions
{
    internal const int Generator = 7;
    internal const int GameplayLayout = 11;
}

public readonly record struct GenerationPassVersion(string Name, int Version);
