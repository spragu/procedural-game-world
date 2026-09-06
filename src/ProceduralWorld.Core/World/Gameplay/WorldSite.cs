namespace ProceduralWorld.Core.World.Gameplay;

public enum WorldSiteKind : byte
{
    Discovery,
    PublicEvent,
    DungeonEntrance,
}

public sealed record WorldSite(
    int Id,
    string RecipeId,
    string Name,
    WorldSiteKind Kind,
    RegionTheme Theme,
    ushort RegionId,
    TilePosition Center,
    float Radius,
    TilePosition Arrival,
    float Danger)
{
    public TilePosition Retreat => new(Center.X * 2 - Arrival.X, Center.Y * 2 - Arrival.Y);
}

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
    private static readonly SiteRecipe[] Recipes =
    [
        new("tide-gauge", "Tide Gauge", WorldSiteKind.Discovery, RegionTheme.TidalFoundry, 0.18f, 0f, 1),
        new("floodgate-relay", "Floodgate Relay", WorldSiteKind.PublicEvent, RegionTheme.TidalFoundry, 0.55f, 0.16f, 1),
        new("intake-vault", "Intake Vault", WorldSiteKind.DungeonEntrance, RegionTheme.TidalFoundry, 0.25f, 0.34f, 3),
        new("prism-marker", "Prism Marker", WorldSiteKind.Discovery, RegionTheme.GlassBarrens, 0.18f, 0f, 1),
        new("resonance-array", "Resonance Array", WorldSiteKind.PublicEvent, RegionTheme.GlassBarrens, 0.55f, 0.16f, 1),
        new("fracture-vault", "Fracture Vault", WorldSiteKind.DungeonEntrance, RegionTheme.GlassBarrens, 0.25f, 0.34f, 3),
        new("memory-plinth", "Memory Plinth", WorldSiteKind.Discovery, RegionTheme.RootboundArchive, 0.18f, 0f, 1),
        new("archive-convergence", "Archive Convergence", WorldSiteKind.PublicEvent, RegionTheme.RootboundArchive, 0.55f, 0.16f, 1),
        new("sealed-repository", "Sealed Repository", WorldSiteKind.DungeonEntrance, RegionTheme.RootboundArchive, 0.25f, 0.34f, 3),
        new("survey-beacon", "Survey Beacon", WorldSiteKind.Discovery, RegionTheme.HighlandRemnant, 0.18f, 0f, 1),
        new("storm-observatory", "Storm Observatory", WorldSiteKind.PublicEvent, RegionTheme.HighlandRemnant, 0.55f, 0.16f, 1),
        new("peak-vault", "Peak Vault", WorldSiteKind.DungeonEntrance, RegionTheme.HighlandRemnant, 0.25f, 0.34f, 3),
    ];

    public static SiteRecipe Get(RegionTheme theme, WorldSiteKind kind) =>
        Recipes.Single(recipe => recipe.Theme == theme && recipe.Kind == kind);
}