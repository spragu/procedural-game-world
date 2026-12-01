using System.Collections.ObjectModel;
using YamlDotNet.RepresentationModel;
using static ProceduralWorld.Core.World.Gameplay.Obstacles.CatalogueYaml;

namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal sealed record StructureTemplate(ObstacleArchetype Archetype, float CellSize, int Width, int Height,
    IReadOnlyList<TilePosition> OccupiedCells);

internal static class StructureCatalogue
{
    private static readonly Lazy<IReadOnlyDictionary<string, StructureTemplate>> Embedded = new(() =>
        new ReadOnlyDictionary<string, StructureTemplate>(ReadEmbedded("Structures", Parse)
            .ToDictionary(template => template.Archetype.Id, StringComparer.Ordinal)));

    internal static IReadOnlyDictionary<string, StructureTemplate> BuiltIn => Embedded.Value;

    private static StructureTemplate Parse(Stream stream, string fileName)
    {
        var fields = Mapping(Read(stream, fileName), fileName, "cellSize", "rows");
        float cellSize = Number(Require(fields, "cellSize", fileName), "cellSize", fileName);
        if (cellSize <= 0f) throw Invalid(fileName, "'cellSize' must be positive.");
        if (Require(fields, "rows", fileName) is not YamlSequenceNode { Children.Count: >= 1 and <= 16 } rows)
            throw Invalid(fileName, "A structure needs 1–16 rows.");
        var pattern = rows.Children.Select(node => Scalar(node, "row", fileName)).ToArray();
        int width = pattern[0].Length;
        if (width > 16 || pattern.Any(row => row.Length != width || row.Any(cell => cell is not ('#' or '.'))))
            throw Invalid(fileName, "Each row must have the same width of 1–16 cells and contain only '#' and '.'.");

        var occupied = new List<TilePosition>();
        for (int y = 0; y < pattern.Length; y++)
            for (int x = 0; x < width; x++)
                if (pattern[y][x] == '#') occupied.Add(new(x, y));
        float widthInUnits = width * cellSize;
        float heightInUnits = pattern.Length * cellSize;
        if (occupied.Count == 0 || !float.IsFinite(widthInUnits) || !float.IsFinite(heightInUnits))
            throw Invalid(fileName, "A structure needs a finite footprint and at least one blocking cell.");

        var archetype = new ObstacleArchetype(IdFromFile(fileName), new(ObstacleFootprintShape.Rectangle, widthInUnits, heightInUnits),
            ObstacleCollision.Solid, ObstacleHeight.Tall, [], 1, ObstacleRotation.QuarterTurns);
        return new(archetype, cellSize, width, pattern.Length, occupied.AsReadOnly());
    }
}
