using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.World;

internal static class BiomeCatalogue
{
    private static readonly Dictionary<string, BiomeId> ById = new(StringComparer.Ordinal);
    private static readonly ushort[] LegacyIndices = new ushort[256];
    private static readonly BiomeId?[] LegacyBiomes = new BiomeId?[256];

    internal static IReadOnlyList<(string Id, int LegacyIndex)> Entries { get; }
    internal static IReadOnlyList<(string Id, int LegacyIndex)> BaseEntries { get; }
    internal const string SignatureResource = "ProceduralWorld.Core.Catalogue.SignatureBiomes.json";

    static BiomeCatalogue()
    {
        Array.Fill(LegacyIndices, ushort.MaxValue);
        var baseEntries = Load("ProceduralWorld.Core.Catalogue.Biomes.json");
        var entries = baseEntries.Concat(Load(SignatureResource)).ToArray();
        var included = new HashSet<BiomeId>();
        foreach (var entry in entries)
        {
            if (entry.LegacyIndex is < 0 or > byte.MaxValue || LegacyBiomes[entry.LegacyIndex] is not null ||
                !Enum.TryParse<BiomeId>(entry.Id, out var biome) || Enum.GetName(typeof(BiomeId), biome) != entry.Id ||
                !included.Add(biome) || !ById.TryAdd(entry.Id, biome))
                throw new InvalidDataException($"Invalid embedded biome catalogue entry '{entry.Id}'.");
            LegacyBiomes[entry.LegacyIndex] = biome;
            LegacyIndices[(byte)biome] = (byte)entry.LegacyIndex;
        }
        if (included.Count != Enum.GetValues(typeof(BiomeId)).Length)
            throw new InvalidDataException("The embedded biome catalogue must list every biome.");
        Entries = Array.AsReadOnly(entries.OrderBy(entry => entry.LegacyIndex)
            .Select(entry => (entry.Id, entry.LegacyIndex)).ToArray());
        BaseEntries = Array.AsReadOnly(baseEntries.OrderBy(entry => entry.LegacyIndex)
            .Select(entry => (entry.Id, entry.LegacyIndex)).ToArray());
    }

    private static Entry[] Load(string resource)
    {
        using var stream = typeof(BiomeCatalogue).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("The embedded biome catalogue is missing.");
        return JsonSerializer.Deserialize<Entry[]>(stream)
            ?? throw new InvalidDataException("The embedded biome catalogue is empty.");
    }

    internal static bool IsSignature(BiomeId biome) => biome >= BiomeId.SaltFlats;
    internal static bool TryGet(string id, out BiomeId biome) => ById.TryGetValue(id, out biome);
    internal static byte LegacyIndex(BiomeId biome) => checked((byte)LegacyIndices[(byte)biome]);
    internal static BiomeId? FromLegacyIndex(byte index) => LegacyBiomes[index];

    private sealed record Entry([property: JsonPropertyName("id")] string Id, [property: JsonPropertyName("legacyIndex")] int LegacyIndex);
}
