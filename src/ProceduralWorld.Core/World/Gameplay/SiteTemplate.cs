namespace ProceduralWorld.Core.World.Gameplay;

internal static class SiteTemplate
{
    public static BiomeId? SurfaceAt(WorldSite site, float offsetX, float offsetY, float tileSize)
    {
        float radius = site.Radius;
        float distance = MathF.Sqrt(offsetX * offsetX + offsetY * offsetY);
        if (distance > radius) return null;
        float line = Math.Max(tileSize * 0.6f, radius * 0.08f);
        bool inlay;
        switch (site.Theme)
        {
            case RegionTheme.TidalFoundry:
                if (Math.Abs(offsetX) > radius * 0.8f || Math.Abs(offsetY) > radius * 0.8f) return null;
                inlay = Math.Abs(Math.Abs(offsetY) - radius * 0.45f) <= line;
                break;
            case RegionTheme.GlassBarrens:
                float diamond = Math.Abs(offsetX) + Math.Abs(offsetY);
                if (diamond > radius) return null;
                inlay = Math.Abs(diamond - radius * 0.6f) <= line;
                break;
            case RegionTheme.RootboundArchive:
                if (Math.Abs(offsetX) > radius * 0.75f || Math.Abs(offsetY) > radius * 0.75f) return null;
                inlay = Math.Abs(Math.Max(Math.Abs(offsetX), Math.Abs(offsetY)) - radius * 0.5f) <= line;
                break;
            default:
                inlay = Math.Abs(distance - radius * 0.7f) <= line ||
                    (distance > radius * 0.3f && (Math.Abs(offsetX) <= line || Math.Abs(offsetY) <= line));
                break;
        }

        if (site.Kind == WorldSiteKind.Discovery && distance > radius * 0.75f) return null;
        if (site.Kind == WorldSiteKind.DungeonEntrance && Math.Abs(offsetY) > radius * 0.55f) return null;
        return inlay ? BiomeId.MeridianInlay : BiomeId.RuinCourt;
    }
}