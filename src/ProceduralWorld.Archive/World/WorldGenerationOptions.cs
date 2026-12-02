using System.Text.Json.Serialization;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.World;

/// <summary>
/// Shape of the landmass carved out of the ocean.
/// </summary>
public enum ContinentShape
{
    /// <summary>A single round-ish continent with ocean on every edge.</summary>
    Island,

    /// <summary>A broad landmass with a ragged, fjord-heavy coast.</summary>
    Continent,

    /// <summary>Several medium islands scattered inside an ocean rim.</summary>
    Archipelago,
}

public enum SeedStreamVersion { LegacyOffsets, NamedV1 }

public enum WindDirection { WestToEast, EastToWest, NorthToSouth, SouthToNorth }

/// <summary>World width, height, and square tile size in world units.</summary>
public readonly record struct WorldSize(float Width, float Height, float TileSize)
{
    internal int RasterWidth() => TileCount(Width, TileSize, nameof(Width));
    internal int RasterHeight() => TileCount(Height, TileSize, nameof(Height));

    public bool TryGetRasterSize(out int width, out int height)
    {
        bool validWidth = TryTileCount(Width, TileSize, out width);
        bool validHeight = TryTileCount(Height, TileSize, out height);
        return validWidth && validHeight;
    }

    private static int TileCount(float units, float tileSize, string parameterName)
    {
        if (!float.IsFinite(tileSize) || tileSize <= 0f)
            throw new ArgumentOutOfRangeException(nameof(tileSize), tileSize, "Tile size must be positive and finite.");

        if (!TryTileCount(units, tileSize, out int tiles))
            throw new ArgumentOutOfRangeException(parameterName, units, "Each side must span a whole number of tiles between 16 and 4096.");
        return tiles;
    }

    private static bool TryTileCount(float units, float tileSize, out int tiles)
    {
        double count = units / (double)tileSize;
        double rounded = Math.Round(count);
        bool valid = float.IsFinite(tileSize) && tileSize > 0f && double.IsFinite(count) &&
            rounded is >= 16 and <= 4096 && Math.Abs(count - rounded) <= rounded * 1e-7;
        tiles = valid ? (int)rounded : 0;
        return valid;
    }
}

/// <summary>
/// Every knob the world generator exposes. Defaults are tuned to produce a
/// believable continent surrounded by open ocean, with difficulty rising toward
/// the interior.
/// </summary>
public sealed record WorldGenerationOptions
{
    private readonly int _width = 512;
    private readonly int _height = 320;

    public int Seed { get; init; } = 1337;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public SeedStreamVersion SeedStreams { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public WindDirection PrevailingWind { get; init; }

    /// <summary>Legacy raster width, or the derived raster width when physical size is set.</summary>
    public int Width { get => Size?.RasterWidth() ?? _width; init => _width = value; }

    /// <summary>Legacy raster height, or the derived raster height when physical size is set.</summary>
    public int Height { get => Size?.RasterHeight() ?? _height; init => _height = value; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldSize? Size { get; init; }

    public ContinentShape Shape { get; init; } = ContinentShape.Continent;

    public GameplayProfile? Gameplay { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CliffTerraces? Terraces { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DangerSource>? DangerSources { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldTerrainLayout? TerrainLayout { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseCoarseSimulation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseFordsAndWaterfalls { get; init; }

    public const float CoarseCellSize = 4f;

    /// <summary>
    /// Normalised distance from each map edge reserved as guaranteed open ocean.
    /// 0.18 means the outer 18% fades toward deep water.
    /// </summary>
    public float OceanRim { get; init; } = 0.18f;

    /// <summary>
    /// Elevation value assigned to the calibrated shoreline. Shape and ocean rim
    /// determine water coverage; this controls relative land height and water depth.
    /// </summary>
    public float SeaLevel { get; init; } = 0.42f;

    /// <summary>Base terrain-noise frequency. Larger values create smaller, busier features.</summary>
    public float TerrainScale { get; init; } = 2.6f;

    /// <summary>How hard the coastline is distorted. This is what kills circular islands.</summary>
    public float CoastWarp { get; init; } = 0.34f;

    /// <summary>Weight of the ridged mountain fractal blended into elevation.</summary>
    public float MountainStrength { get; init; } = 0.42f;

    /// <summary>0 = uniform climate, 1 = strong pole-to-equator temperature banding.</summary>
    public float LatitudeStrength { get; init; } = 0.85f;

    /// <summary>Global temperature offset in [-1, 1]. Negative = ice age.</summary>
    public float TemperatureBias { get; init; }

    /// <summary>Global moisture offset in [-1, 1]. Negative = arid world.</summary>
    public float MoistureBias { get; init; }

    /// <summary>
    /// Target river sources for the world. Map dimensions change raster resolution,
    /// not this count. Set to 0 to disable rivers and hydrology-created lakes.
    /// </summary>
    public int RiverCount { get; init; } = 42;

    /// <summary>
    /// Width of the fuzzy band between biomes, in threshold units. Higher values
    /// interleave neighbouring biomes over a wider strip for gradual transitions.
    /// </summary>
    public float TransitionSoftness { get; init; } = 0.055f;

    /// <summary>
    /// How strongly the radial danger field reshapes terrain, climate and biome
    /// choice. 0 disables the difficulty gradient; 1 makes the interior brutal.
    /// </summary>
    public float DifficultyStrength { get; init; } = 0.85f;

    /// <summary>
    /// Exponent applied to normalised centre-proximity when building the danger
    /// field. Values above 1 keep the safe outer ring generous and compress the
    /// worst danger into the core.
    /// </summary>
    public float DifficultyCurve { get; init; } = 1.6f;

    /// <summary>
    /// How irregular the danger rings are. 0 gives perfect concentric bands,
    /// higher values give organic lobed zones that follow the terrain.
    /// </summary>
    public float DifficultyWarp { get; init; } = 0.28f;

    public void Validate()
    {
        if (PrevailingWind is < WindDirection.WestToEast or > WindDirection.SouthToNorth)
            throw new ArgumentOutOfRangeException(nameof(PrevailingWind));
        if (SeedStreams is not (SeedStreamVersion.LegacyOffsets or SeedStreamVersion.NamedV1)) throw new ArgumentOutOfRangeException(nameof(SeedStreams));
        Terraces?.Validate();
        if (DangerSources is { } sources) DangerSource.Validate(sources);
        if (TerrainLayout is { } layout && !Enum.IsDefined(typeof(WorldTerrainLayout), layout))
            throw new ArgumentOutOfRangeException(nameof(TerrainLayout));
        if (Width is < 16 or > 4096) throw new ArgumentOutOfRangeException(nameof(Width));
        if (Height is < 16 or > 4096) throw new ArgumentOutOfRangeException(nameof(Height));
        if (RiverCount < 0) throw new ArgumentOutOfRangeException(nameof(RiverCount));

        if (!Enum.IsDefined(typeof(ContinentShape), Shape))
            throw new ArgumentOutOfRangeException(nameof(Shape), Shape, "Unknown landmass shape.");

        RequireFinite(OceanRim, nameof(OceanRim));
        RequireFinite(SeaLevel, nameof(SeaLevel));
        RequireFinite(TerrainScale, nameof(TerrainScale));
        RequireFinite(CoastWarp, nameof(CoastWarp));
        RequireFinite(MountainStrength, nameof(MountainStrength));
        RequireFinite(LatitudeStrength, nameof(LatitudeStrength));
        RequireFinite(TemperatureBias, nameof(TemperatureBias));
        RequireFinite(MoistureBias, nameof(MoistureBias));
        RequireFinite(TransitionSoftness, nameof(TransitionSoftness));
        RequireFinite(DifficultyStrength, nameof(DifficultyStrength));
        RequireFinite(DifficultyCurve, nameof(DifficultyCurve));
        RequireFinite(DifficultyWarp, nameof(DifficultyWarp));

        if (SeaLevel is <= 0.05f or >= 0.95f)
            throw new ArgumentOutOfRangeException(nameof(SeaLevel), SeaLevel, "Sea level must be within (0.05, 0.95).");

        if (OceanRim is < 0f or > 0.45f)
            throw new ArgumentOutOfRangeException(nameof(OceanRim), OceanRim, "Ocean rim must be within [0, 0.45].");

        if (DifficultyStrength is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(DifficultyStrength), DifficultyStrength, "Difficulty strength must be within [0, 1].");

        if (DifficultyCurve is < 0.25f or > 6f)
            throw new ArgumentOutOfRangeException(nameof(DifficultyCurve), DifficultyCurve, "Difficulty curve must be within [0.25, 6].");

        if (DifficultyWarp is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(DifficultyWarp), DifficultyWarp, "Difficulty warp must be within [0, 1].");

        GetGameplayProfile()?.GetScale(Width, Height, Size?.TileSize);
        if (UseCoarseSimulation)
        {
            var shape = GetWorldScale(Width, Height);
            float subdivisions = CoarseCellSize / shape.TileSize;
            if (subdivisions < 1f || MathF.Abs(subdivisions - MathF.Round(subdivisions)) > 1e-5f ||
                !new WorldSize(shape.Width, shape.Height, CoarseCellSize).TryGetRasterSize(out _, out _) ||
                Gameplay is { MinimumRouteWidth: < CoarseCellSize })
                throw new ArgumentException("Coarse simulation needs world dimensions and gameplay tiles that divide into four-unit cells, " +
                    "and a route width of at least four units.", nameof(UseCoarseSimulation));
        }
    }

    internal GameplayProfile? GetGameplayProfile()
    {
        if (Size is not { } size || Gameplay is not { } profile)
            return Gameplay;

        float extent = Math.Max(size.Width, size.Height);
        return profile.WorldExtent == extent ? profile : profile with { WorldExtent = extent };
    }

    internal WorldScale GetWorldScale(int width, int height)
    {
        float tileSize = Size?.TileSize ?? (Gameplay is { } profile
            ? profile.WorldExtent / Math.Max(width, height)
            : 2f);
        return new WorldScale(tileSize, width * tileSize, height * tileSize);
    }

    private static void RequireFinite(float value, string parameterName)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(parameterName, value, "Value must be finite.");
    }
}
