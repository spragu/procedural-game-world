using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.World.Gameplay;

[Flags]
public enum GameplayReservation : ushort
{
    None = 0,
    PrimaryRoute = 1,
    AlternateRoute = 2,
    Arena = 4,
    NoSpawn = 8,
    Crossing = 16,
    Starter = 32,
    OptionalSite = 64,
    NetworkRoad = 128,
    ObstacleKeepOut = 256,
    NoBuild = 512,
}

public enum ProgressionStage : byte
{
    Frontier,
    Heartland,
    Endgame,
}

public enum LandmarkPattern : byte
{
    Gatehouse,
    Terraces,
    ConcentricCourt,
}

public sealed record WorldLandmark(string Name, TilePosition Center, float Radius, IReadOnlyList<TilePosition> Entrances)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }
    public ProgressionStage Stage { get; init; } = ProgressionStage.Endgame;
    public LandmarkPattern Pattern { get; init; } = LandmarkPattern.ConcentricCourt;
    public float RouteDistance { get; init; }
    public float TargetDanger { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldTemplatePlacement? Template { get; init; }
}

public sealed record GameplayQualityReport(
    int WalkableTiles,
    int PlayableTiles,
    int DisconnectedAreas,
    int RegionCount,
    int CrossingCount,
    float MinimumRouteClearance,
    float ArenaClearance,
    float StarterDanger,
    int PlacementAttempts = 0,
    int RouteRepairCrossings = 0,
    int ProgressionLandmarks = 0,
    float EndgameDanger = 0f,
    float EndgameDistanceToCenter = 0f,
    float MainRouteLength = 0f,
    int OptionalSites = 0,
    int PublicEventSites = 0,
    int DungeonEntrances = 0,
    int EncounterLocations = 0,
    int SpawnPoints = 0,
    int CoastalLandings = 1,
    int RegionalRoads = 0,
    float RegionalLoopLength = 0f,
    float ApproachTravelRatio = 1f)
{
    // Derived from terrain when the report is built. Version 1 archive metadata retains its original shape.
    [JsonIgnore]
    public CrossingSpacingReport? CrossingSpacing { get; init; }
}
