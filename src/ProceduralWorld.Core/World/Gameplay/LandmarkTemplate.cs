namespace ProceduralWorld.Core.World.Gameplay;

internal static class LandmarkTemplate
{
    public static BiomeId? SurfaceAt(WorldLandmark landmark, float offsetX, float offsetY, float tileSize)
    {
        var from = landmark.Entrances[0];
        var to = landmark.Entrances[^1];
        bool horizontal = Math.Abs(to.X - from.X) >= Math.Abs(to.Y - from.Y);
        var pattern = GameplayTemplateCatalogue.Current.Landmarks[landmark.Pattern];
        return horizontal ? pattern.SurfaceAt(offsetX, offsetY, landmark.Radius, tileSize)
            : pattern.SurfaceAt(offsetY, offsetX, landmark.Radius, tileSize);
    }
}
