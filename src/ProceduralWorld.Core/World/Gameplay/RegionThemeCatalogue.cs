using System.Text.Json;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.Noise;

namespace ProceduralWorld.Core.World.Gameplay;

internal sealed class RegionThemeCatalogue
{
    internal sealed record Theme(string Id, string Title, RegionTheme Family, bool Fallback, BiomeId[] Biomes,
        string[] Names, RegionModifiers Modifiers);

    internal const string ResourceName = "ProceduralWorld.Core.Catalogue.RegionThemes.json";
    private static readonly Lazy<RegionThemeCatalogue> Embedded = new(Load);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };
    private readonly int[] _byBiome = new int[256];
    private readonly int[] _byFamily = new int[Enum.GetValues<RegionTheme>().Length];

    private RegionThemeCatalogue(Theme[] themes)
    {
        Themes = Array.AsReadOnly(themes);
        Array.Fill(_byBiome, -1);
        Array.Fill(_byFamily, -1);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < themes.Length; index++)
        {
            var theme = themes[index];
            if (string.IsNullOrWhiteSpace(theme.Id) || theme.Id.Any(character => character is not (>= 'a' and <= 'z') and not '-') ||
                !ids.Add(theme.Id) || string.IsNullOrWhiteSpace(theme.Title) || theme.Names is not { Length: > 0 } ||
                theme.Names.Any(string.IsNullOrWhiteSpace) || theme.Biomes is not { Length: > 0 } ||
                theme.Modifiers is not { SiteDensityMultiplier: >= .1 and <= 4, EncounterBudgetMultiplier: >= .1f and <= 4f })
                throw new InvalidDataException($"Invalid region theme '{theme.Id}'.");
            if (theme.Fallback)
            {
                if (_byFamily[(int)theme.Family] >= 0) throw new InvalidDataException($"Multiple fallbacks for {theme.Family}.");
                _byFamily[(int)theme.Family] = index;
            }
            foreach (var biome in theme.Biomes)
            {
                if (_byBiome[(int)biome] >= 0) throw new InvalidDataException($"Multiple region themes for {biome}.");
                _byBiome[(int)biome] = index;
            }
        }
        if (_byFamily.Contains(-1)) throw new InvalidDataException("The region theme catalogue is missing a fallback family.");
    }

    internal static RegionThemeCatalogue Current => Embedded.Value;
    internal IReadOnlyList<Theme> Themes { get; }

    internal int ThemeIndex(WorldTile tile, float tileSize)
    {
        int index = _byBiome[(int)tile.Biome];
        return index >= 0 ? index : _byFamily[(int)RegionPlanner.ThemeOf(tile, tileSize)];
    }

    internal static string Name(Theme theme, int seed, TilePosition anchor, HashSet<string> used)
    {
        ulong locationSeed = ((ulong)(uint)seed << 32) ^ ((ulong)(uint)anchor.X << 16) ^ (uint)anchor.Y;
        int first = (int)(new SplitMix64(locationSeed).NextUInt() % (uint)theme.Names.Length);
        for (int offset = 0; offset < theme.Names.Length; offset++)
        {
            string candidate = theme.Names[(first + offset) % theme.Names.Length];
            if (used.Add(candidate)) return candidate;
        }
        return FormattableString.Invariant($"{theme.Names[first]} ({anchor.X}, {anchor.Y})");
    }

    private static RegionThemeCatalogue Load()
    {
        using var resource = typeof(RegionThemeCatalogue).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException("The region theme catalogue is missing.");
        var themes = JsonSerializer.Deserialize<Theme[]>(resource, Json);
        if (themes is not { Length: >= 4 and <= 32 }) throw new InvalidDataException("Invalid region theme count.");
        return new RegionThemeCatalogue(themes);
    }
}
