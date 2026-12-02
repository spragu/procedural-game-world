namespace ProceduralWorld.Core.World.Gameplay;

internal static class SiteTemplate
{
    public static BiomeId? SurfaceAt(WorldSite site, float offsetX, float offsetY, float tileSize)
    {
        var catalogue = GameplayTemplateCatalogue.Current;
        return catalogue.SitesByTheme[site.Theme].SurfaceAt(offsetX, offsetY, site.Radius, tileSize,
            catalogue.SiteClips.GetValueOrDefault(site.Kind));
    }
}
