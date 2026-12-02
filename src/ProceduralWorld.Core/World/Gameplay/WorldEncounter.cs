namespace ProceduralWorld.Core.World.Gameplay;

public static class EncounterCatalog
{
    public static EncounterFamily FamilyFor(RegionTheme theme) =>
        (GameplayTemplateCatalogue.Current.Encounters.FirstOrDefault(recipe => recipe.Theme == theme) ??
            GameplayTemplateCatalogue.Current.Encounters[^1]).Family;

    public static EncounterPattern PatternFor(EncounterFamily family) =>
        (GameplayTemplateCatalogue.Current.Encounters.FirstOrDefault(recipe => recipe.Family == family) ??
            GameplayTemplateCatalogue.Current.Encounters[^1]).Pattern;

    public static string FamilyName(EncounterFamily family) =>
        (GameplayTemplateCatalogue.Current.Encounters.FirstOrDefault(recipe => recipe.Family == family) ??
            GameplayTemplateCatalogue.Current.Encounters[^1]).FamilyName;

    public static string PatternName(EncounterPattern pattern) =>
        (GameplayTemplateCatalogue.Current.Encounters.FirstOrDefault(recipe => recipe.Pattern == pattern) ??
            GameplayTemplateCatalogue.Current.Encounters[^1]).PatternName;
}
