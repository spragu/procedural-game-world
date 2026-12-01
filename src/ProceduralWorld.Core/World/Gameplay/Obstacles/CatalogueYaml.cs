using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class CatalogueYaml
{
    internal static IEnumerable<T> ReadEmbedded<T>(string group, Func<Stream, string, T> parse)
    {
        string prefix = $"ProceduralWorld.Core.Catalogue.{group}.";
        var assembly = typeof(CatalogueYaml).Assembly;
        foreach (string resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Missing catalogue resource '{resource}'.");
            yield return parse(stream, resource[prefix.Length..]);
        }
    }

    internal static YamlNode Read(Stream source, string fileName)
    {
        using var reader = new StreamReader(source, leaveOpen: true);
        var yaml = new YamlStream();
        try
        {
            yaml.Load(reader);
        }
        catch (Exception exception) when (exception is YamlException or InvalidOperationException)
        {
            throw Invalid(fileName, exception.Message, exception);
        }

        if (yaml.Documents.Count != 1) throw Invalid(fileName, "Expected one YAML document.");
        return yaml.Documents[0].RootNode;
    }

    internal static Dictionary<string, YamlNode> Mapping(YamlNode node, string fileName, params string[] allowed)
    {
        if (node is not YamlMappingNode mapping) throw Invalid(fileName, "Expected a mapping.");
        var values = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
        foreach (var (key, value) in mapping.Children)
        {
            string name = Scalar(key, "mapping key", fileName);
            if (allowed.Length != 0 && !allowed.Contains(name, StringComparer.Ordinal))
                throw Invalid(fileName, $"Unknown field '{name}'.");
            if (!values.TryAdd(name, value)) throw Invalid(fileName, $"Duplicate field '{name}'.");
        }
        return values;
    }

    internal static YamlNode Require(Dictionary<string, YamlNode> mapping, string field, string fileName) =>
        mapping.TryGetValue(field, out var node) ? node : throw Invalid(fileName, $"Missing field '{field}'.");

    internal static string Scalar(YamlNode node, string field, string fileName) =>
        node is YamlScalarNode { Value: { Length: > 0 } text } ? text : throw Invalid(fileName, $"'{field}' needs a value.");

    internal static float Number(YamlNode node, string field, string fileName)
    {
        string text = Scalar(node, field, fileName);
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value))
            throw Invalid(fileName, $"'{field}' must be a finite number.");
        return value;
    }

    internal static bool IsStableId(string id) => id.Length is > 0 and <= 64 && char.IsAsciiLetterLower(id[0]) &&
        id[^1] != '-' && !id.Contains("--", StringComparison.Ordinal) &&
        id.All(value => char.IsAsciiLetterLower(value) || char.IsAsciiDigit(value) || value == '-');

    internal static string IdFromFile(string fileName)
    {
        string id = Path.GetFileNameWithoutExtension(fileName);
        return IsStableId(id) ? id : throw Invalid(fileName, "The file name must be a lower-case catalogue id.");
    }

    internal static InvalidDataException Invalid(string fileName, string message, Exception? inner = null) =>
        new($"Invalid catalogue file '{fileName}'. {message}", inner);
}
