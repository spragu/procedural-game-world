using System.Text.Json.Serialization;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Archive;

public sealed record WorldArchiveObstacleDefinition(
    string Id,
    string Shape,
    float Width,
    float Depth,
    string Collision,
    string Height,
    IReadOnlyList<string> Tags,
    int Variants,
    string Rotation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorldArchiveStructureFootprint? Structure)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TerrainEffectId { get; init; }
}

public sealed record WorldArchiveStructureFootprint(
    float CellSize,
    int Columns,
    int Rows,
    IReadOnlyList<TilePosition> OccupiedCells);

public sealed record WorldArchiveCatalogueSnapshot(
    int Version,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TraversalSha256,
    IReadOnlyList<WorldArchiveObstacleDefinition> Obstacles)
{
    internal const string EntryName = "metadata/catalogues.json";
    internal const int MaximumArchiveBytes = 2 * 1024 * 1024;

    internal void Validate(WorldArchiveCatalogues? catalogues, TerrainTraversalRules traversal)
    {
        if (Version != 1 || catalogues is null || Obstacles is null || Obstacles.Count != catalogues.ObstacleArchetypes.Count
            || !string.Equals(TraversalSha256, TraversalDigest(traversal), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Archive catalogue snapshot does not match the declared catalogues and traversal table.");
        var ids = catalogues.ObstacleArchetypes.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var obstacle in Obstacles)
        {
            if (obstacle is null || !ids.Remove(obstacle.Id) ||
                obstacle.Shape is not ("circle" or "rectangle") || !Positive(obstacle.Width) || !Positive(obstacle.Depth) ||
                obstacle.Shape == "circle" && obstacle.Width != obstacle.Depth ||
                obstacle.Collision is not ("solid" or "low" or "concealment" or "hazard" or "cosmetic") ||
                obstacle.TerrainEffectId is { } effect && (obstacle.Collision != "hazard" || !WorldArchiveCatalogues.IsStableId(effect)) ||
                obstacle.Height is not ("ground" or "low" or "tall") || obstacle.Variants <= 0 ||
                obstacle.Rotation is not ("fixed" or "quarter-turns" or "free") || obstacle.Tags is null ||
                obstacle.Tags.Any(tag => !WorldArchiveCatalogues.IsStableId(tag)) ||
                obstacle.Tags.Distinct(StringComparer.Ordinal).Count() != obstacle.Tags.Count)
                throw new InvalidDataException("Archive catalogue snapshot contains an invalid obstacle definition.");
            if (obstacle.Structure is { } structure &&
                (obstacle.Shape != "rectangle" || !Positive(structure.CellSize) ||
                 structure.Columns is < 1 or > 16 || structure.Rows is < 1 or > 16 ||
                 structure.Columns * structure.CellSize != obstacle.Width || structure.Rows * structure.CellSize != obstacle.Depth ||
                 structure.OccupiedCells is not { Count: > 0 } cells ||
                 cells.Distinct().Count() != cells.Count ||
                 cells.Any(cell => (uint)cell.X >= structure.Columns || (uint)cell.Y >= structure.Rows)))
                throw new InvalidDataException("Archive catalogue snapshot contains an invalid compound footprint.");
        }
    }

    private static bool Positive(float value) => float.IsFinite(value) && value > 0f;

    internal static string? TraversalDigest(TerrainTraversalRules traversal) =>
        traversal.ArchiveJson.IsEmpty ? null : WorldArchiveHash.Sha256(traversal.ArchiveJson);

    internal Dictionary<ushort, WorldArchiveObstacleDefinition> IndexObstacles(WorldArchiveCatalogues catalogues)
    {
        var byId = Obstacles.ToDictionary(definition => definition.Id, StringComparer.Ordinal);
        return catalogues.ObstacleArchetypes.ToDictionary(entry => checked((ushort)entry.Index), entry => byId[entry.Id]);
    }
}
