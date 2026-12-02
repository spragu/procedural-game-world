namespace ProceduralWorld.Core.World.Gameplay;

internal static class WorldFeatureIdentity
{
    // This coordinate stride is fixed so that changing a map's width cannot renumber its sites.
    private const int CoordinateStride = 4096;

    internal static int Site(TilePosition center) => checked(center.Y * CoordinateStride + center.X + 1);

    internal static string Landmark(TilePosition center) => FormattableString.Invariant($"landmark:{center.X}:{center.Y}");
}
