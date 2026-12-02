namespace ProceduralWorld.Core.World.Gameplay;

internal sealed record SiteRecipe(
    string Id,
    string Name,
    WorldSiteKind Kind,
    RegionTheme Theme,
    float RadiusScale,
    float MinimumDanger,
    int RarityDenominator);

internal static class SiteCatalog
{
    public static SiteRecipe Get(RegionTheme theme, WorldSiteKind kind) =>
        GameplayTemplateCatalogue.Current.Sites.Single(recipe => recipe.Theme == theme && recipe.Kind == kind);
}
