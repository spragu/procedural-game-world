using System.Collections.ObjectModel;
using System.Globalization;
using YamlDotNet.RepresentationModel;
using static ProceduralWorld.Core.World.Gameplay.Obstacles.CatalogueYaml;

namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class ObstacleCatalogue
{
    private static readonly Lazy<IReadOnlyDictionary<string, ObstacleArchetype>> Embedded = new(() =>
        new ReadOnlyDictionary<string, ObstacleArchetype>(ReadEmbedded("Obstacles", Parse)
            .ToDictionary(archetype => archetype.Id, StringComparer.Ordinal)));
    private static readonly Lazy<IReadOnlyDictionary<string, ObstacleArchetype>> AuthoredEmbedded = new(() =>
        new ReadOnlyDictionary<string, ObstacleArchetype>(ReadEmbedded("AuthoredObstacles", Parse)
            .ToDictionary(archetype => archetype.Id, StringComparer.Ordinal)));
    private static readonly Lazy<IReadOnlyDictionary<string, ObstacleArchetype>> LowEmbedded = new(() =>
        new ReadOnlyDictionary<string, ObstacleArchetype>(ReadEmbedded("LowObstacles", Parse)
            .ToDictionary(archetype => archetype.Id, StringComparer.Ordinal)));
    private static readonly Lazy<IReadOnlyDictionary<string, ObstacleArchetype>> ConcealmentEmbedded = new(() =>
        new ReadOnlyDictionary<string, ObstacleArchetype>(ReadEmbedded("ConcealmentObstacles", Parse)
            .ToDictionary(archetype => archetype.Id, StringComparer.Ordinal)));
    private static readonly Lazy<IReadOnlyDictionary<string, ObstacleArchetype>> HazardEmbedded = new(() =>
        new ReadOnlyDictionary<string, ObstacleArchetype>(ReadEmbedded("HazardObstacles", Parse)
            .ToDictionary(archetype => archetype.Id, StringComparer.Ordinal)));
    private static readonly Lazy<IReadOnlyDictionary<string, ObstacleArchetype>> SignatureEmbedded = new(() =>
        new ReadOnlyDictionary<string, ObstacleArchetype>(ReadEmbedded("SignatureObstacles", Parse)
            .ToDictionary(archetype => archetype.Id, StringComparer.Ordinal)));

    internal static IReadOnlyDictionary<string, ObstacleArchetype> BuiltIn => Embedded.Value;
    internal static IReadOnlyDictionary<string, ObstacleArchetype> Authored => AuthoredEmbedded.Value;
    internal static IReadOnlyDictionary<string, ObstacleArchetype> Low => LowEmbedded.Value;
    internal static IReadOnlyDictionary<string, ObstacleArchetype> Concealment => ConcealmentEmbedded.Value;
    internal static IReadOnlyDictionary<string, ObstacleArchetype> Hazards => HazardEmbedded.Value;
    internal static IReadOnlyDictionary<string, ObstacleArchetype> Signature => SignatureEmbedded.Value;

    internal static ObstacleArchetype? Find(string id) => BuiltIn.GetValueOrDefault(id) ?? Authored.GetValueOrDefault(id) ?? Low.GetValueOrDefault(id)
        ?? Concealment.GetValueOrDefault(id) ?? Hazards.GetValueOrDefault(id) ?? Signature.GetValueOrDefault(id);

    internal static ObstacleArchetype LoadFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Parse(stream, Path.GetFileName(path));
    }

    private static ObstacleArchetype Parse(Stream stream, string fileName)
    {
        var values = Mapping(Read(stream, fileName), fileName, "footprint", "collision", "height", "tags", "variants", "rotation", "terrainEffect");
        string id = IdFromFile(fileName);

        var footprint = ReadFootprint(Require(values, "footprint", fileName), fileName);
        var collision = Field("collision") switch
        {
            "solid" => ObstacleCollision.Solid,
            "low" => ObstacleCollision.Low,
            "concealment" => ObstacleCollision.Concealment,
            "hazard" => ObstacleCollision.Hazard,
            "cosmetic" => ObstacleCollision.Cosmetic,
            _ => throw Invalid(fileName, "Unknown collision class."),
        };
        var height = Field("height") switch
        {
            "ground" => ObstacleHeight.Ground,
            "low" => ObstacleHeight.Low,
            "tall" => ObstacleHeight.Tall,
            _ => throw Invalid(fileName, "Unknown height class."),
        };
        if (Require(values, "tags", fileName) is not YamlSequenceNode tagNodes)
            throw Invalid(fileName, "'tags' must be a list.");
        var tags = tagNodes.Children.Select(node => Scalar(node, "tag", fileName)).ToArray();
        if (tags.Any(tag => !IsStableId(tag)) || tags.Distinct(StringComparer.Ordinal).Count() != tags.Length)
            throw Invalid(fileName, "Tags must be unique lower-case catalogue ids.");

        if (!int.TryParse(Field("variants"), NumberStyles.None, CultureInfo.InvariantCulture, out int variants) || variants < 1)
            throw Invalid(fileName, "'variants' must be a positive integer.");
        var rotation = Field("rotation") switch
        {
            "fixed" => ObstacleRotation.Fixed,
            "quarter-turns" => ObstacleRotation.QuarterTurns,
            "free" => ObstacleRotation.Free,
            _ => throw Invalid(fileName, "Unknown rotation rule."),
        };

        string? effect = values.TryGetValue("terrainEffect", out var effectNode) ? Scalar(effectNode, "terrainEffect", fileName) : null;
        if (collision == ObstacleCollision.Hazard ? effect is null || !IsStableId(effect) : effect is not null)
            throw Invalid(fileName, "Hazards require a stable terrain effect ID.");
        return new(id, footprint, collision, height, Array.AsReadOnly(tags), variants, rotation) { TerrainEffectId = effect };

        string Field(string name) => Scalar(Require(values, name, fileName), name, fileName);
    }

    private static ObstacleFootprint ReadFootprint(YamlNode node, string fileName)
    {
        var fields = Mapping(node, fileName, "shape", "radius", "width", "depth");
        string shape = Scalar(Require(fields, "shape", fileName), "shape", fileName);
        if (shape == "circle" && !fields.ContainsKey("width") && !fields.ContainsKey("depth"))
        {
            float diameter = 2f * Dimension("radius");
            if (!float.IsFinite(diameter)) throw Invalid(fileName, "Circle diameter is outside the supported range.");
            return new(ObstacleFootprintShape.Circle, diameter, diameter);
        }
        if (shape == "rectangle" && !fields.ContainsKey("radius"))
            return new(ObstacleFootprintShape.Rectangle, Dimension("width"), Dimension("depth"));
        throw Invalid(fileName, "A footprint needs a circle radius or rectangle width and depth.");

        float Dimension(string field)
        {
            float value = Number(Require(fields, field, fileName), field, fileName);
            if (value <= 0f) throw Invalid(fileName, $"'{field}' must be positive.");
            return value;
        }
    }
}
