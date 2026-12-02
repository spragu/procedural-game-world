using System.Text.Json;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.World;

internal sealed record WorldOverrideLayer
{
    internal const int MaximumBytes = 256 * 1024;
    internal const string PassName = "authored overrides";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public required int Version { get; init; }
    public BiomePatch[] PaintBiome { get; init; } = [];
    public TileRectangle[] NoBuild { get; init; } = [];
    public ObstacleOverride[] RemoveObstacles { get; init; } = [];
    public ObstacleOverride[] PlaceObstacles { get; init; } = [];
    public SiteOverride[] PinSites { get; init; } = [];

    internal static WorldOverrideLayer Parse(ReadOnlySpan<byte> bytes)
    {
        var layer = JsonSerializer.Deserialize<WorldOverrideLayer>(bytes, Json);
        if (layer is not { Version: 1 } || layer.PaintBiome is null || layer.NoBuild is null || layer.RemoveObstacles is null ||
            layer.PlaceObstacles is null || layer.PinSites is null)
            throw new InvalidDataException("Expected an authored override layer, version 1.");
        long count = (long)layer.PaintBiome.Length + layer.NoBuild.Length + layer.RemoveObstacles.Length +
            layer.PlaceObstacles.Length + layer.PinSites.Length;
        if (count is < 1 or > 1024)
            throw new InvalidDataException("An override layer requires 1 to 1,024 operations.");
        return layer;
    }
}

internal readonly record struct BiomePatch([property: JsonRequired] TileRectangle Bounds, [property: JsonRequired] BiomeId Biome);

internal readonly record struct TileRectangle(
    [property: JsonRequired] int X, [property: JsonRequired] int Y,
    [property: JsonRequired] int Width, [property: JsonRequired] int Height);

internal readonly record struct ObstacleOverride(
    [property: JsonRequired] string Archetype, [property: JsonRequired] int X, [property: JsonRequired] int Y,
    float? Scale = null, int Variant = 0, float RotationDegrees = 0);

internal readonly record struct SiteOverride(
    [property: JsonRequired] string Name, [property: JsonRequired] WorldSiteKind Kind,
    [property: JsonRequired] int X, [property: JsonRequired] int Y, [property: JsonRequired] float Radius);
