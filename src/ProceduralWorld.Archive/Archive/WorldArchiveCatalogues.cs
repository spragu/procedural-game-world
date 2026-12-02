using System.Text.Json.Serialization;
using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Archive;

public sealed record WorldArchiveCatalogueEntry([property: JsonRequired] string Id, [property: JsonRequired] int Index);

public sealed record WorldArchiveCatalogues(
    IReadOnlyList<WorldArchiveCatalogueEntry> Biomes,
    IReadOnlyList<WorldArchiveCatalogueEntry> ObstacleArchetypes,
    IReadOnlyList<WorldArchiveCatalogueEntry> RegionThemes)
{
    public BiomeId?[] ReadBiomeIndices()
    {
        ValidateEntries(Biomes, "biomes", byte.MaxValue);
        ValidateEntries(ObstacleArchetypes, "obstacle archetypes", ushort.MaxValue);
        ValidateEntries(RegionThemes, "region themes", ushort.MaxValue);
        var byIndex = new BiomeId?[256];
        foreach (var entry in Biomes)
        {
            if (!BiomeCatalogue.TryGet(entry.Id, out var biome))
                throw new InvalidDataException($"Archive declares an unknown biome '{entry.Id}'.");
            byIndex[entry.Index] = biome;
        }
        return byIndex;
    }

    public static BiomeId? ReadLegacyBiome(byte index) => BiomeCatalogue.FromLegacyIndex(index);

    internal ushort[] WriteBiomeIndices()
    {
        var decoding = ReadBiomeIndices();
        var indices = new ushort[256];
        Array.Fill(indices, ushort.MaxValue);
        for (int index = 0; index < decoding.Length; index++)
            if (decoding[index] is { } biome) indices[(byte)biome] = (ushort)index;
        return indices;
    }

    internal static bool IsStableId(string? id) => id is { Length: >= 1 and <= 64 }
        && id.All(character => character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or '.');

    private static void ValidateEntries(IReadOnlyList<WorldArchiveCatalogueEntry>? entries, string name, int maximumIndex)
    {
        if (entries is null || entries.Count < 1 || entries.Count > Math.Min(4096, maximumIndex + 1))
            throw new InvalidDataException($"Archive catalogue '{name}' has an invalid entry count.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var indices = new HashSet<int>();
        foreach (var entry in entries)
        {
            if (entry is null || entry.Index < 0 || entry.Index > maximumIndex || !IsStableId(entry.Id) ||
                !ids.Add(entry.Id) || !indices.Add(entry.Index))
                throw new InvalidDataException($"Archive catalogue '{name}' has an invalid or duplicate entry.");
        }
    }
}
