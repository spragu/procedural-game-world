using System.Text;
using System.Text.Json;

namespace ProceduralWorld.Core.World.Gameplay;

public sealed class TerrainTraversalRules
{
    private readonly float[] _movementMultipliers;
    private readonly byte[]? _archiveJson;
    private readonly HashSet<BiomeId>? _explicitBiomes;

    private TerrainTraversalRules(float[] movementMultipliers, byte[]? archiveJson, HashSet<BiomeId>? explicitBiomes = null)
    {
        _movementMultipliers = movementMultipliers;
        _archiveJson = archiveJson;
        _explicitBiomes = explicitBiomes;
    }

    internal const string ArchiveEntryName = "metadata/traversal.json";
    internal const int MaximumArchiveBytes = 16 * 1024;
    internal static TerrainTraversalRules Legacy { get; } = new(DefaultMultipliers(), null);
    internal static TerrainTraversalRules Current { get; } = LoadCurrent();

    internal ReadOnlySpan<byte> ArchiveJson => _archiveJson;
    public bool HasExplicitTable => _archiveJson is not null;
    public float Multiplier(BiomeId biome) => _movementMultipliers[(byte)biome];
    public bool CanWalk(BiomeId biome) => Multiplier(biome) > 0f;
    public bool TryGetExplicitMultiplier(BiomeId biome, out float multiplier)
    {
        multiplier = Multiplier(biome);
        return _explicitBiomes?.Contains(biome) == true;
    }
    internal bool AllowsSiteOrLanding(BiomeId biome) => CanWalk(biome) && !Biomes.Get(biome).IsWater && biome != BiomeId.Glacier;

    /// <summary>Parses a standalone traversal table using the same rules as an embedded archive entry.</summary>
    public static TerrainTraversalRules ReadJson(ReadOnlyMemory<byte> json)
    {
        if (json.Length is < 1 or > MaximumArchiveBytes)
            throw new InvalidDataException("Traversal table size is out of bounds.");
        try { return Read(json.ToArray()); }
        catch (JsonException error) { throw new InvalidDataException("Traversal table contains malformed JSON.", error); }
    }

    internal static TerrainTraversalRules Read(byte[] json)
    {
        if (json.Length is < 1 or > MaximumArchiveBytes) throw new InvalidDataException("Traversal table size is out of bounds.");
        using var document = JsonDocument.Parse(json);
        var table = document.RootElement;
        if (table.ValueKind != JsonValueKind.Object || !table.TryGetProperty("version", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int format) || format != 1 ||
            !table.TryGetProperty("movementMultipliers", out var entries) || entries.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Expected a version 1 traversal table with movement multipliers.");

        var multipliers = DefaultMultipliers();
        var seen = new HashSet<BiomeId>();
        foreach (var entry in entries.EnumerateObject())
        {
            if (!BiomeCatalogue.TryGet(entry.Name, out var biome) || !seen.Add(biome) ||
                entry.Value.ValueKind != JsonValueKind.Number || !entry.Value.TryGetSingle(out float multiplier) ||
                !float.IsFinite(multiplier) || multiplier is < 0f or > 1f)
                throw new InvalidDataException($"Invalid traversal multiplier for '{entry.Name}'.");
            multipliers[(byte)biome] = multiplier;
        }

        return new(multipliers, json, seen);
    }

    private static TerrainTraversalRules LoadCurrent()
    {
        using var stream = typeof(TerrainTraversalRules).Assembly.GetManifestResourceStream("ProceduralWorld.Core.Catalogue.Traversal.json")
            ?? throw new InvalidOperationException("The embedded traversal table is missing.");
        using var reader = new StreamReader(stream);
        return Read(Encoding.UTF8.GetBytes(reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal)));
    }

    private static float[] DefaultMultipliers()
    {
        var multipliers = new float[256];
        foreach (BiomeId biome in Enum.GetValues(typeof(BiomeId)))
            multipliers[(byte)biome] = Biomes.Get(biome).IsPassable ? 1f : 0f;
        return multipliers;
    }
}
