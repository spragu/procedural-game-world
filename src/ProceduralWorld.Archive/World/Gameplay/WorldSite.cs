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
