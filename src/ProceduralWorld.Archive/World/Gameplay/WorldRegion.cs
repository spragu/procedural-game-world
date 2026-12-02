using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.World.Gameplay;

public enum RegionTheme : byte
{
    TidalFoundry,
    GlassBarrens,
    RootboundArchive,
    HighlandRemnant,
}

public sealed record RegionModifiers(double SiteDensityMultiplier, float EncounterBudgetMultiplier);
public enum BiomeEnclaveKind : byte { Oasis, Glade, HotSpring }
public sealed record BiomeEnclave(BiomeEnclaveKind Kind, TilePosition Center, float Radius, int TileCount);
public sealed record BiomeProvince(float TemperatureOffset, float MoistureOffset, IReadOnlyList<BiomeEnclave> Enclaves);

public sealed record WorldRegion(
    ushort Id,
    string Name,
    RegionTheme Theme,
    TilePosition Anchor,
    int TileCount,
    float AverageDanger,
    IReadOnlyList<ushort> Neighbors)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SiteDensityWeight { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ThemeId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RegionModifiers? Modifiers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BiomeProvince? Province { get; init; }
}
