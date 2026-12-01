namespace ProceduralWorld.Core.World;

internal static class WorldGenerationScale
{
    // Scale raster distances to the shape of the world at a 512-tile reference size.
    public static float MapRelativeFactor(int width, int height) => Math.Max(width, height) / 512f;

    // Scale physical distances measured against the game's 2-unit reference tile.
    public static float WorldUnitFactor(float tileSize) => 2f / tileSize;
}
