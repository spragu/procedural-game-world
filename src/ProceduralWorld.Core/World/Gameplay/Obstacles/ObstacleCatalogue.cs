using System.Collections.ObjectModel;
using System.Globalization;
using YamlDotNet.RepresentationModel;
using static ProceduralWorld.Core.World.Gameplay.Obstacles.CatalogueYaml;

namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class ObstacleCatalogue
{
    private const string ResourcePrefix = "ProceduralWorld.Core.Catalogue.Obstacles.";
    private static readonly Lazy<IReadOnlyDictionary<string, ObstacleArchetype>> Embedded = new(LoadEmbedded);

    internal static IReadOnlyDictionary<string, ObstacleArchetype> BuiltIn => Embedded.Value;

    internal static ObstacleArchetype LoadFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Parse(stream, Path.GetFileName(path));
    }

    private static ReadOnlyDictionary<string, ObstacleArchetype> LoadEmbedded()
    {
        var assembly = typeof(ObstacleCatalogue).Assembly;
        var result = new Dictionary<string, ObstacleArchetype>(StringComparer.Ordinal);
        foreach (string resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Missing obstacle catalogue resource '{resource}'.");
            var archetype = Parse(stream, resource[ResourcePrefix.Length..]);
            result.Add(archetype.Id, archetype);
        }
        return new ReadOnlyDictionary<string, ObstacleArchetype>(result);
    }

    private static ObstacleArchetype Parse(Stream stream, string fileName)
    {
        var values = Mapping(Read(stream, fileName), fileName, "footprint", "collision", "height", "tags", "variants", "rotation");
        string id = Path.GetFileNameWithoutExtension(fileName);
        if (!IsStableId(id)) throw Invalid(fileName, "The file name must be a lower-case catalogue id.");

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

        return new(id, footprint, collision, height, Array.AsReadOnly(tags), variants, rotation);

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
