using YamlDotNet.RepresentationModel;
using static ProceduralWorld.Core.World.Gameplay.Obstacles.CatalogueYaml;

namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class ScatterCatalogue
{
    private static readonly Lazy<IReadOnlyList<ScatterRule>> Embedded = new(() =>
        Array.AsReadOnly(ReadEmbedded("Scatter", Parse).ToArray()));
    private static readonly Lazy<IReadOnlyList<ScatterRule>> Low = new(() =>
        Array.AsReadOnly(ReadEmbedded("LowScatter", Parse).ToArray()));
    private static readonly Lazy<IReadOnlyList<ScatterRule>> Concealment = new(() =>
        Array.AsReadOnly(ReadEmbedded("ConcealmentScatter", Parse).ToArray()));
    private static readonly Lazy<IReadOnlyList<ScatterRule>> Hazards = new(() =>
        Array.AsReadOnly(ReadEmbedded("HazardScatter", Parse).ToArray()));
    private static readonly Lazy<IReadOnlyList<ScatterRule>> Signature = new(() =>
        Array.AsReadOnly(ReadEmbedded("SignatureScatter", Parse).ToArray()));

    internal static IReadOnlyList<ScatterRule> BuiltIn => Embedded.Value;
    internal static IReadOnlyList<ScatterRule> For(WorldObstacleLayers layers)
    {
        if (layers == WorldObstacleLayers.None) return BuiltIn;
        var rules = BuiltIn.ToList();
        if (layers.HasFlag(WorldObstacleLayers.Low)) rules.AddRange(Low.Value);
        if (layers.HasFlag(WorldObstacleLayers.Concealment)) rules.AddRange(Concealment.Value);
        if (layers.HasFlag(WorldObstacleLayers.Hazards)) rules.AddRange(Hazards.Value);
        if (layers.HasFlag(WorldObstacleLayers.SignatureBiomes)) rules.AddRange(Signature.Value);
        return rules.AsReadOnly();
    }

    internal static ScatterRule LoadFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Parse(stream, Path.GetFileName(path));
    }

    private static ScatterRule Parse(Stream stream, string fileName)
    {
        var fields = Mapping(Read(stream, fileName), fileName, "biomes", "regionTheme", "danger", "layers");
        if (Require(fields, "biomes", fileName) is not YamlSequenceNode biomeNodes || biomeNodes.Children.Count == 0)
            throw Invalid(fileName, "'biomes' must be a non-empty list.");
        var biomes = biomeNodes.Children.Select(node => ReadEnum<BiomeId>(node, "biomes", fileName)).ToArray();
        if (biomes.Distinct().Count() != biomes.Length) throw Invalid(fileName, "Biomes must be unique.");

        RegionTheme? theme = fields.TryGetValue("regionTheme", out var themeNode)
            ? ReadEnum<RegionTheme>(themeNode, "regionTheme", fileName)
            : null;
        var danger = ReadRange(fields, "danger", 1f, fileName);
        if (Require(fields, "layers", fileName) is not YamlSequenceNode layerNodes || layerNodes.Children.Count == 0)
            throw Invalid(fileName, "'layers' must be a non-empty list.");
        var layers = layerNodes.Children.Select(node => ReadLayer(node, fileName)).ToArray();
        return new(IdFromFile(fileName), Array.AsReadOnly(biomes), theme, danger, Array.AsReadOnly(layers));
    }

    private static ScatterLayer ReadLayer(YamlNode node, string fileName)
    {
        var fields = Mapping(node, fileName, "archetypes", "spacing", "patch", "slope", "moisture", "distanceToWater",
            "distanceToRoad", "structure", "per10000SquareUnits");
        if (fields.TryGetValue("structure", out var structureNode))
        {
            string id = Scalar(structureNode, "structure", fileName);
            if (!IsStableId(id)) throw Invalid(fileName, "'structure' must be a catalogue id.");
            if (!StructureCatalogue.BuiltIn.ContainsKey(id)) throw Invalid(fileName, $"Unknown structure template '{id}'.");
            if (fields.Count != 2 || !fields.ContainsKey("per10000SquareUnits"))
                throw Invalid(fileName, "A structure layer needs a structure ID and density.");
            return new StructureScatterLayer(id, Positive(fields, "per10000SquareUnits", fileName));
        }
        if (fields.ContainsKey("per10000SquareUnits")) throw Invalid(fileName, "An archetype layer uses 'spacing'.");

        var weightNodes = Mapping(Require(fields, "archetypes", fileName), fileName);
        if (weightNodes.Count == 0) throw Invalid(fileName, "A layer must name at least one archetype.");
        var archetypes = new List<WeightedObstacle>(weightNodes.Count);
        foreach (string id in weightNodes.Keys.Order(StringComparer.Ordinal))
        {
            var archetype = ObstacleCatalogue.Find(id) ?? throw Invalid(fileName, $"Unknown obstacle archetype '{id}'.");
            archetypes.Add(new(archetype, Positive(weightNodes, id, fileName)));
        }

        var patch = Mapping(Require(fields, "patch", fileName), fileName, "wavelength", "coverage");
        float coverage = Number(Require(patch, "coverage", fileName), "coverage", fileName);
        if (coverage is < 0f or > 1f) throw Invalid(fileName, "Patch coverage must be between zero and one.");
        return new ArchetypeScatterLayer(archetypes.AsReadOnly(), Positive(fields, "spacing", fileName),
            Positive(patch, "wavelength", fileName), coverage, ReadRange(fields, "slope", float.PositiveInfinity, fileName),
            ReadRange(fields, "moisture", 1f, fileName), ReadRange(fields, "distanceToWater", float.PositiveInfinity, fileName),
            ReadRange(fields, "distanceToRoad", float.PositiveInfinity, fileName));
    }

    private static ScatterRange ReadRange(Dictionary<string, YamlNode> fields, string key, float limit, string fileName)
    {
        if (!fields.TryGetValue(key, out var node)) return new(0f, limit);
        var range = Mapping(node, fileName, "min", "max");
        float min = range.TryGetValue("min", out var minNode) ? Number(minNode, $"{key}.min", fileName) : 0f;
        float max = range.TryGetValue("max", out var maxNode) ? Number(maxNode, $"{key}.max", fileName) : limit;
        if (min < 0f || min > max || max > limit) throw Invalid(fileName, $"Invalid '{key}' range.");
        return new(min, max);
    }

    private static float Positive(Dictionary<string, YamlNode> fields, string field, string fileName)
    {
        float value = Number(Require(fields, field, fileName), field, fileName);
        return value > 0f ? value : throw Invalid(fileName, $"'{field}' must be positive.");
    }

    private static T ReadEnum<T>(YamlNode node, string field, string fileName) where T : struct, Enum
    {
        string text = Scalar(node, field, fileName);
        return Enum.TryParse<T>(text, out var value) && Enum.GetName(value) == text
            ? value : throw Invalid(fileName, $"Unknown '{field}' value '{text}'.");
    }
}
