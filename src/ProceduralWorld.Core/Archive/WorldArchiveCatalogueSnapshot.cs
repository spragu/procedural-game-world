using System.Security.Cryptography;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorldArchiveStructureFootprint? Structure);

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

    internal static WorldArchiveCatalogueSnapshot Create(TerrainTraversalRules traversal)
    {
        var objects = ObstacleCatalogue.BuiltIn.Values.Select(archetype => FromArchetype(archetype, null))
            .Concat(StructureCatalogue.BuiltIn.Values.Select(template => FromArchetype(template.Archetype,
                new(template.CellSize, template.Width, template.Height, template.OccupiedCells))))
            .OrderBy(definition => definition.Id, StringComparer.Ordinal).ToArray();
        return new(1, TraversalDigest(traversal), objects);
    }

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

    private static WorldArchiveObstacleDefinition FromArchetype(ObstacleArchetype archetype, WorldArchiveStructureFootprint? structure) =>
        new(archetype.Id, archetype.Footprint.Shape.ToString().ToLowerInvariant(), archetype.Footprint.Width,
            archetype.Footprint.Depth, archetype.Collision.ToString().ToLowerInvariant(), archetype.Height.ToString().ToLowerInvariant(),
            archetype.Tags, archetype.Variants, archetype.Rotation == ObstacleRotation.QuarterTurns
                ? "quarter-turns" : archetype.Rotation.ToString().ToLowerInvariant(), structure);

    private static bool Positive(float value) => float.IsFinite(value) && value > 0f;

    private static string? TraversalDigest(TerrainTraversalRules traversal) =>
        traversal.ArchiveJson.IsEmpty ? null : Convert.ToHexString(SHA256.HashData(traversal.ArchiveJson));
}
