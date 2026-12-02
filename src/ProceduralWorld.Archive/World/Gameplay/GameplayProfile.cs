using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.World.Gameplay;

public sealed record GameplayProfile
{
    public const int MaximumRegionCount = 256;

    public float WorldExtent { get; init; } = 1024f;
    public float PlayerRadius { get; init; } = GameplayScale.Default.PlayerRadius;
    public float MovementSpeed { get; init; } = GameplayScale.Default.MovementSpeed;
    public float MinimumRouteWidth { get; init; } = GameplayScale.Default.MinimumRouteWidth;
    public float ArenaRadius { get; init; } = GameplayScale.Default.ArenaRadius;
    public float ArenaExitWidth { get; init; } = GameplayScale.Default.ArenaExitWidth;
    public float MinimumLandmarkDistance { get; init; } = 80f;
    public float MaximumStarterDanger { get; init; } = 0.16f;
    public int RegionCount { get; init; } = 12;
    public int SitesPerRegion { get; init; } = 3;
    public float MinimumSiteSpacing { get; init; } = 48f;
    public int CoastalLandingCount { get; init; } = 4;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameplayContentDensity? ContentDensity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseCatalogueThemes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FollowTerrainRegions { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseAuthoredTemplates { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ArenaCoverTemplate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public WorldObstacleLayers ExtraObstacles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TerrainAwareRoads { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseRoadHierarchy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseCoarseRoadSearch { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseBiomeProvinces { get; init; }

    public WorldScale GetScale(WorldMap map)
    {
        if (map is null) throw new ArgumentNullException(nameof(map));
        return GetScale(map.Width, map.Height, map.Options.Size?.TileSize);
    }

    internal WorldScale GetScale(int width, int height, float? explicitTileSize = null)
    {
        Validate();
        float tileSize = explicitTileSize ?? WorldExtent / Math.Max(width, height);
        if (tileSize > MinimumRouteWidth)
            throw new ArgumentException("Gameplay tiles must be no larger than the minimum route width. Reduce the tile size or increase the route width.");
        return new WorldScale(tileSize, width * tileSize, height * tileSize);
    }

    public void Validate()
    {
        Positive(WorldExtent, nameof(WorldExtent));
        Positive(PlayerRadius, nameof(PlayerRadius));
        Positive(MovementSpeed, nameof(MovementSpeed));
        Positive(MinimumRouteWidth, nameof(MinimumRouteWidth));
        Positive(ArenaRadius, nameof(ArenaRadius));
        Positive(ArenaExitWidth, nameof(ArenaExitWidth));
        Positive(MinimumLandmarkDistance, nameof(MinimumLandmarkDistance));
        Positive(MinimumSiteSpacing, nameof(MinimumSiteSpacing));
        if (!float.IsFinite(MaximumStarterDanger) || MaximumStarterDanger is < 0f or > 0.34f)
            throw new ArgumentOutOfRangeException(nameof(MaximumStarterDanger));
        if (MinimumRouteWidth < PlayerRadius * 2f || MinimumRouteWidth > WorldExtent)
            throw new ArgumentOutOfRangeException(nameof(MinimumRouteWidth));
        if (ArenaExitWidth < MinimumRouteWidth || ArenaExitWidth > ArenaRadius * 2f)
            throw new ArgumentOutOfRangeException(nameof(ArenaExitWidth));
        if (ArenaRadius < PlayerRadius || ArenaRadius > WorldExtent / 2f)
            throw new ArgumentOutOfRangeException(nameof(ArenaRadius));
        if (MinimumLandmarkDistance > WorldExtent)
            throw new ArgumentOutOfRangeException(nameof(MinimumLandmarkDistance));
        if (RegionCount is < 1 or > MaximumRegionCount)
            throw new ArgumentOutOfRangeException(nameof(RegionCount));
        if (SitesPerRegion is < 0 or > 6)
            throw new ArgumentOutOfRangeException(nameof(SitesPerRegion));
        if (CoastalLandingCount != 0 && CoastalLandingCount is < 3 or > 8)
            throw new ArgumentOutOfRangeException(nameof(CoastalLandingCount));
        ContentDensity?.Validate();
        if (ArenaCoverTemplate is { } template && (template.Length is < 1 or > 64 ||
            template.Any(character => character is not (>= 'a' and <= 'z') and not '-')))
            throw new ArgumentOutOfRangeException(nameof(ArenaCoverTemplate));
        if ((ExtraObstacles & ~(WorldObstacleLayers.Low | WorldObstacleLayers.Concealment | WorldObstacleLayers.Hazards |
            WorldObstacleLayers.SignatureBiomes)) != 0)
            throw new ArgumentOutOfRangeException(nameof(ExtraObstacles));
    }

    private static void Positive(float value, string parameterName)
    {
        if (!float.IsFinite(value) || value <= 0f)
            throw new ArgumentOutOfRangeException(parameterName, value, "Value must be positive and finite.");
    }
}

public readonly record struct WorldScale(float TileSize, float Width, float Height);

public readonly record struct TilePosition(int X, int Y);
