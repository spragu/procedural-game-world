namespace ProceduralWorld.Core.World.Gameplay;

internal static class LandmarkTemplate
{
    public static BiomeId? SurfaceAt(WorldLandmark landmark, float offsetX, float offsetY, float tileSize)
    {
        float radius = landmark.Radius;
        float distance = MathF.Sqrt(offsetX * offsetX + offsetY * offsetY);
        if (distance > radius) return null;
        var from = landmark.Entrances[0];
        var to = landmark.Entrances[^1];
        bool horizontal = Math.Abs(to.X - from.X) >= Math.Abs(to.Y - from.Y);
        float along = Math.Abs(horizontal ? offsetX : offsetY);
        float across = Math.Abs(horizontal ? offsetY : offsetX);
        float line = Math.Max(tileSize * 0.55f, radius * 0.055f);

        bool inlay;
        switch (landmark.Pattern)
        {
            case LandmarkPattern.Gatehouse:
                if (along > radius * 0.9f || across > radius * 0.6f) return null;
                inlay = Math.Abs(along - radius * 0.55f) <= line && across > radius * 0.15f;
                break;
            case LandmarkPattern.Terraces:
                if (along + across > radius * 1.25f) return null;
                inlay = Math.Abs(across - radius * 0.4f) <= line || Math.Abs(across - radius * 0.75f) <= line;
                break;
            default:
                inlay = Math.Abs(distance - radius * 0.58f) <= line || Math.Abs(distance - radius * 0.85f) <= line;
                break;
        }

        return inlay ? BiomeId.MeridianInlay : BiomeId.RuinCourt;
    }
}