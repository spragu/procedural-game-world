using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.World;

/// <summary>Versioned inputs for a repeatable world generation run.</summary>
public sealed record WorldRecipe
{
    public const int CurrentVersion = 1;
    public const int MaximumPhase = 8;
    public const string CenteredExpedition = "centered-expedition";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };
    [Flags]
    private enum CatalogueFeatures
    {
        None = 0, RegionThemes = 1, Sites = 2, Arenas = 4, LowObstacles = 8, Concealment = 16, Hazards = 32,
        SignatureBiomes = 64, DungeonBiomes = 128,
    }

    private static readonly ConcurrentDictionary<CatalogueFeatures, IReadOnlyDictionary<string, string>> EmbeddedCatalogues = new();

    public required int Version { get; init; }
    public required string Id { get; init; }
    public required WorldGenerationOptions Options { get; init; }
    public required string LayoutArchetype { get; init; }
    public required int GeneratorVersion { get; init; }
    public required int? GameplayLayoutVersion { get; init; }
    public required IReadOnlyDictionary<string, string> CatalogueVersions { get; init; }
    public string? OverrideLayer { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OverrideSha256 { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Phase { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NameGeography { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonLayout? Dungeon { get; init; }
    private WorldOverrideLayer? AuthoredOverrides { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldRecipeSource? OriginalSource { get; init; }

    public static WorldRecipe Create(string id, WorldGenerationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options = WorldArchetypes.Configure(options);
        return new WorldRecipe
        {
            Version = CurrentVersion, Id = id, Options = options, LayoutArchetype = WorldArchetypes.Name(options.TerrainLayout),
            GeneratorVersion = WorldGenerator.VersionFor(options), GameplayLayoutVersion = LayoutVersion(options),
            CatalogueVersions = CataloguesFor(options),
        };
    }

    public static WorldRecipe CreateDungeon(string id, int seed, DungeonLayout layout, WorldSize? size = null)
    {
        var options = new WorldGenerationOptions
        {
            Seed = seed, Size = size ?? new WorldSize(256, 192, 2), RiverCount = 0,
            Gameplay = new GameplayProfile { ArenaRadius = 12, RegionCount = 6, SitesPerRegion = 0, CoastalLandingCount = 0 },
        };
        return Create(id, options) with
        {
            Dungeon = layout, LayoutArchetype = DungeonGenerator.Archetype(layout),
            GameplayLayoutVersion = DungeonGenerator.LayoutVersion,
            CatalogueVersions = CataloguesFor(options, dungeon: true),
        };
    }

    public static WorldRecipe Read(string path)
    {
        using var stream = File.OpenRead(path);
        var recipe = Read(stream);
        if (recipe.OverrideLayer is { } relative)
        {
            string sidecar = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, relative);
            using var input = File.OpenRead(sidecar);
            if (input.Length is < 1 or > WorldOverrideLayer.MaximumBytes)
                throw new InvalidDataException("The authored override file is outside the supported size range.");
            var bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            recipe = recipe.WithOverrideBytes(bytes);
        }
        return recipe;
    }

    public static WorldRecipe Read(Stream input)
    {
        var recipe = JsonSerializer.Deserialize<WorldRecipe>(input, Json)
            ?? throw new InvalidDataException("Expected a world recipe.");
        recipe.Validate();
        return recipe;
    }

    public WorldRecipe WithOverrideBytes(ReadOnlySpan<byte> bytes)
    {
        if (OverrideLayer is null || bytes.Length is < 1 or > WorldOverrideLayer.MaximumBytes ||
            !Convert.ToHexString(SHA256.HashData(bytes)).Equals(OverrideSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Recipe '{Id}' override SHA-256 does not match the sidecar.");
        return this with { AuthoredOverrides = WorldOverrideLayer.Parse(bytes) };
    }

    public WorldRecipe WithOptions(WorldGenerationOptions options) =>
        options == Options ? this : Create(Id, options) with
        {
            OverrideLayer = OverrideLayer, OverrideSha256 = OverrideSha256, AuthoredOverrides = AuthoredOverrides,
            Phase = Phase,
            NameGeography = NameGeography,
            Dungeon = Dungeon,
            LayoutArchetype = Dungeon is { } dungeon ? DungeonGenerator.Archetype(dungeon) : WorldArchetypes.Name(options.TerrainLayout),
            GameplayLayoutVersion = Dungeon is null ? LayoutVersion(options) : DungeonGenerator.LayoutVersion,
            CatalogueVersions = CataloguesFor(options, Dungeon is not null),
        };

    public void Write(string path)
    {
        Validate();
        using var stream = File.Create(path);
        Write(stream);
    }

    public void Write(Stream stream)
    {
        Validate();
        JsonSerializer.Serialize(stream, this, Json);
        stream.WriteByte((byte)'\n');
    }

    public WorldGenerationResult Generate(CancellationToken cancellationToken = default) =>
        Generate(progress: null, cancellationToken);

    public WorldGenerationResult Generate(IProgress<WorldGenerationProgress>? progress, CancellationToken cancellationToken = default)
    {
        Validate();
        var effective = WorldArchetypes.Configure(Options);
        string archetype = Dungeon is { } dungeon ? DungeonGenerator.Archetype(dungeon) : WorldArchetypes.Name(effective.TerrainLayout);
        int? version = Dungeon is null ? LayoutVersion(effective) : DungeonGenerator.LayoutVersion;
        if (LayoutArchetype != archetype || GeneratorVersion != WorldGenerator.VersionFor(effective) || GameplayLayoutVersion != version)
            throw new InvalidDataException($"Recipe '{Id}' requires its recorded generator and layout version.");
        var catalogues = CataloguesFor(effective, Dungeon is not null);
        if (catalogues.Count != CatalogueVersions.Count ||
            catalogues.Any(entry => !CatalogueVersions.TryGetValue(entry.Key, out var digest) || digest != entry.Value))
            throw new InvalidDataException($"Recipe '{Id}' requires its recorded catalogue versions.");
        if (OverrideLayer is not null && AuthoredOverrides is null)
            throw new InvalidDataException($"Recipe '{Id}' must be loaded beside its authored overrides.");
        var result = Dungeon is { } layout ? DungeonGenerator.Generate(effective, layout, progress, cancellationToken)
            : WorldGenerator.GenerateDetailed(effective, progress: progress, cancellationToken: cancellationToken);
        if (OverrideLayer is not null) result = WorldOverridePass.Apply(result, AuthoredOverrides!, cancellationToken);
        if (Phase != 0) result = WorldPhasePass.Apply(result, Phase, cancellationToken);
        return NameGeography ? WorldGeographyNames.Apply(result, cancellationToken) : result;
    }

    internal static int? LayoutVersion(WorldGenerationOptions options) => options.Gameplay is null ? null
        : options.Gameplay.UseCoarseRoadSearch ? 29
        : options.Gameplay.ExtraObstacles.HasFlag(WorldObstacleLayers.SignatureBiomes) ? 27
        : options.Gameplay.UseBiomeProvinces ? 26
        : options.UseFordsAndWaterfalls ? 25
        : options.Gameplay.UseRoadHierarchy ? 24
        : options.Gameplay.TerrainAwareRoads ? 23
        : options.Gameplay.ExtraObstacles.HasFlag(WorldObstacleLayers.Hazards) ? 22
        : options.Gameplay.ExtraObstacles.HasFlag(WorldObstacleLayers.Concealment) ? 21
        : options.Gameplay.ExtraObstacles.HasFlag(WorldObstacleLayers.Low) ? 20
        : options.Gameplay.ArenaCoverTemplate is not null ? 19
        : options.Gameplay.UseAuthoredTemplates ? 18
        : options.Gameplay.FollowTerrainRegions ? 17
        : options.Gameplay.UseCatalogueThemes ? 16
        : DangerSourceLayout.HasSpatialSources(options) ? 15
        : options.Gameplay.ContentDensity is null ? GameplayWorld.LayoutVersion : GameplayContentDensity.LayoutVersion;

    private void Validate()
    {
        if (Version != CurrentVersion || string.IsNullOrWhiteSpace(Id) || Id.Length > 64 ||
            string.IsNullOrWhiteSpace(LayoutArchetype) || Options is null || GeneratorVersion < 1 ||
            GameplayLayoutVersion is < 1 || (Options.Gameplay is null) != (GameplayLayoutVersion is null) ||
            CatalogueVersions is null || CatalogueVersions.Values.Any(value => !IsHash(value)) ||
            OriginalSource is { } source && (!IsHash(source.ArchiveSha256) || !IsHash(source.TerrainFingerprint)
                || source.GeneratorRevision is not { Length: 40 } revision || !revision.All(Uri.IsHexDigit)))
            throw new InvalidDataException("Recipe version, identity, catalogue versions or original source is invalid.");
        if ((OverrideLayer is null) != (OverrideSha256 is null) || OverrideLayer is { } path &&
            (!IsHash(OverrideSha256) || Path.IsPathRooted(path) || path.Contains(':') ||
                path.Split('/', '\\').Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or "..") ||
                Options.Gameplay is null))
            throw new InvalidDataException("Authored overrides require gameplay, a path relative to the recipe and an exact SHA-256.");
        if (Phase is < 0 or > MaximumPhase)
            throw new InvalidDataException($"World phase must be between 0 and {MaximumPhase}.");
        if (Dungeon is { } dungeon && (!Enum.IsDefined(dungeon) || Options.Gameplay is null || Options.TerrainLayout is not null ||
            Options.Terraces is not null || Options.UseCoarseSimulation || Options.RiverCount != 0 || Options.Gameplay.CoastalLandingCount != 0))
            throw new InvalidDataException("A dungeon needs a gameplay profile without a coast, terrain archetype, terraces or rivers.");
        Options.Validate();
    }

    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static IReadOnlyDictionary<string, string> CataloguesFor(WorldGenerationOptions options, bool dungeon = false)
    {
        CatalogueFeatures features = CatalogueFeatures.None;
        if (dungeon) features |= CatalogueFeatures.DungeonBiomes;
        if (options.Gameplay?.UseCatalogueThemes == true) features |= CatalogueFeatures.RegionThemes;
        if (options.Gameplay?.UseAuthoredTemplates == true) features |= CatalogueFeatures.Sites;
        if (options.Gameplay?.ArenaCoverTemplate is not null) features |= CatalogueFeatures.Arenas;
        if (options.Gameplay?.ExtraObstacles.HasFlag(WorldObstacleLayers.Low) == true) features |= CatalogueFeatures.LowObstacles;
        if (options.Gameplay?.ExtraObstacles.HasFlag(WorldObstacleLayers.Concealment) == true) features |= CatalogueFeatures.Concealment;
        if (options.Gameplay?.ExtraObstacles.HasFlag(WorldObstacleLayers.Hazards) == true) features |= CatalogueFeatures.Hazards;
        if (options.Gameplay?.ExtraObstacles.HasFlag(WorldObstacleLayers.SignatureBiomes) == true) features |= CatalogueFeatures.SignatureBiomes;
        return EmbeddedCatalogues.GetOrAdd(features, ReadCatalogueVersions);
    }

    private static IReadOnlyDictionary<string, string> ReadCatalogueVersions(CatalogueFeatures features)
    {
        var versions = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var core = typeof(WorldGenerator).Assembly;
        var archive = typeof(WorldGenerationOptions).Assembly;
        Record("biomes", archive, "ProceduralWorld.Core.Catalogue.Biomes.json");
        Record("traversal", archive, "ProceduralWorld.Core.Catalogue.Traversal.json");
        Record("gameplayScale", archive, "ProceduralWorld.Core.GameplayScale.json");
        Record("obstacles", core, "ProceduralWorld.Core.Catalogue.Obstacles.");
        Record("scatter", core, "ProceduralWorld.Core.Catalogue.Scatter.");
        Record("structures", core, "ProceduralWorld.Core.Catalogue.Structures.");
        if (features.HasFlag(CatalogueFeatures.RegionThemes)) Record("regionThemes", core, RegionThemeCatalogue.ResourceName);
        if ((features & (CatalogueFeatures.Sites | CatalogueFeatures.Arenas)) != 0)
        {
            Record("legacyGameplayTemplates", core, GameplayTemplateCatalogue.ResourceName);
            Record("authoredObstacles", core, "ProceduralWorld.Core.Catalogue.AuthoredObstacles.");
        }
        if (features.HasFlag(CatalogueFeatures.Sites)) Record("authoredGameplayTemplates", core, AuthoredTilePattern.ResourceName);
        if (features.HasFlag(CatalogueFeatures.Arenas)) Record("arenaTemplates", core, AuthoredTilePattern.ArenaResourceName);
        if (features.HasFlag(CatalogueFeatures.LowObstacles))
        {
            Record("lowObstacles", core, "ProceduralWorld.Core.Catalogue.LowObstacles.");
            Record("lowScatter", core, "ProceduralWorld.Core.Catalogue.LowScatter.");
        }
        if (features.HasFlag(CatalogueFeatures.Concealment))
        {
            Record("concealmentObstacles", core, "ProceduralWorld.Core.Catalogue.ConcealmentObstacles.");
            Record("concealmentScatter", core, "ProceduralWorld.Core.Catalogue.ConcealmentScatter.");
        }
        if (features.HasFlag(CatalogueFeatures.Hazards))
        {
            Record("hazardObstacles", core, "ProceduralWorld.Core.Catalogue.HazardObstacles.");
            Record("hazardScatter", core, "ProceduralWorld.Core.Catalogue.HazardScatter.");
        }
        if (features.HasFlag(CatalogueFeatures.SignatureBiomes))
        {
            Record("signatureBiomes", archive, BiomeCatalogue.SignatureResource);
            Record("signatureObstacles", core, "ProceduralWorld.Core.Catalogue.SignatureObstacles.");
            Record("signatureScatter", core, "ProceduralWorld.Core.Catalogue.SignatureScatter.");
        }
        if (features.HasFlag(CatalogueFeatures.DungeonBiomes)) Record("dungeonBiomes", archive, BiomeCatalogue.DungeonResource);
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(versions);

        void Record(string key, System.Reflection.Assembly assembly, string prefix)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (string name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            {
                using var resource = new StreamReader(assembly.GetManifestResourceStream(name)!);
                hash.AppendData(Encoding.UTF8.GetBytes(name + "\n"));
                string content = resource.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
                hash.AppendData(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
            }
            versions.Add(key, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
    }
}

public sealed record WorldRecipeSource(string GeneratorRevision, string ArchiveSha256, string TerrainFingerprint);
