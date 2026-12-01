using System.Text.Json.Serialization;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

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
    public ProgressionStage Stage { get; init; } = ProgressionStage.Endgame;
    public LandmarkPattern Pattern { get; init; } = LandmarkPattern.ConcentricCourt;
    public float RouteDistance { get; init; }
    public float TargetDanger { get; init; }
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

public sealed class GameplayWorld
{
    private readonly GameplayReservation[] _reservations;
    private readonly WorldTileCollision[]? _collision;
    private ObstacleKeepOutField? _obstacleKeepOut;

    internal GameplayWorld(
        RegionMap regions,
        TilePosition entry,
        WorldLandmark landmark,
        WorldRoute[] routes,
        List<WorldCrossing> crossings,
        GameplayReservation[] reservations,
        GameplayQualityReport quality,
        WorldLandmark[]? landmarks = null,
        WorldSite[]? sites = null,
        WorldEncounter[]? encounters = null,
        WorldRoadNetwork? roadNetwork = null,
        WorldTileCollision[]? collision = null,
        WorldObstacle[]? obstacles = null)
    {
        Regions = regions;
        Entry = entry;
        Landmark = landmark;
        Landmarks = Array.AsReadOnly(landmarks ?? [landmark]);
        Sites = Array.AsReadOnly(sites ?? []);
        Encounters = Array.AsReadOnly(encounters ?? []);
        Routes = Array.AsReadOnly(routes);
        Crossings = crossings.AsReadOnly();
        _reservations = reservations;
        _collision = collision;
        Obstacles = Array.AsReadOnly(obstacles ?? []);
        Quality = quality;
        RoadNetwork = roadNetwork;
        Landings = roadNetwork?.Landings ?? Array.AsReadOnly(new[]
        {
            new WorldLanding(1, 0, "Coastal landing", entry, regions.Traversal.Profile.MinimumRouteWidth * 2f,
                routes.FirstOrDefault()?.TravelSeconds ?? 0f, regions.RegionAt(entry.X, entry.Y)),
        });
    }

    public const int LayoutVersion = 10;
    public WorldMap Terrain => Regions.Traversal.Terrain;
    public GameplayProfile Profile => Regions.Traversal.Profile;
    public TraversalMap Traversal => Regions.Traversal;
    public RegionMap Regions { get; }
    public TilePosition Entry { get; }
    public WorldLandmark Landmark { get; }
    public IReadOnlyList<WorldLandmark> Landmarks { get; }
    public IReadOnlyList<WorldSite> Sites { get; }
    public IReadOnlyList<WorldEncounter> Encounters { get; }
    public IReadOnlyList<WorldObstacle> Obstacles { get; }
    public IReadOnlyList<WorldRoute> Routes { get; }
    public WorldRoadNetwork? RoadNetwork { get; }
    public IReadOnlyList<WorldLanding> Landings { get; }
    public IReadOnlyList<WorldCrossing> Crossings { get; }
    public GameplayQualityReport Quality { get; }
    public GameplayReservation ReservationAt(int x, int y) => Terrain.InBounds(x, y)
        ? _reservations[y * Terrain.Width + x] : GameplayReservation.None;
    public WorldTileCollision CollisionAt(int x, int y) => _collision is not null && Terrain.InBounds(x, y)
        ? _collision[Terrain.Index(x, y)] : WorldTileCollision.None;
    public float ObstacleKeepOutDistanceAt(int x, int y) => GetObstacleKeepOut().DistanceAt(x, y);
    public bool CanSpawnAt(int x, int y) => Traversal.CanOccupy(x, y) && Regions.RegionAt(x, y) != 0 &&
        (ReservationAt(x, y) & GameplayReservation.NoSpawn) == 0;
    public WorldLanding? LandingAt(int x, int y)
    {
        if (!Terrain.InBounds(x, y)) return null;
        var position = new TilePosition(x, y);
        foreach (var landing in Landings)
            if (CrossingPlanner.SquaredDistance(position, landing.Center) * Traversal.Scale.TileSize * Traversal.Scale.TileSize <=
                landing.SafeRadius * landing.SafeRadius) return landing;
        return null;
    }
    public bool CanPlayerSpawnAt(int x, int y)
    {
        if (!Traversal.CanOccupy(x, y) || LandingAt(x, y) is not { } landing) return false;
        float radius = Math.Max(0f, landing.SafeRadius - Profile.PlayerRadius);
        return CrossingPlanner.SquaredDistance(new(x, y), landing.Center) * Traversal.Scale.TileSize * Traversal.Scale.TileSize <= radius * radius;
    }
    public WorldLandmark? LandmarkAt(int x, int y)
    {
        if (!Terrain.InBounds(x, y)) return null;
        foreach (var landmark in Landmarks)
        {
            float deltaX = (x - landmark.Center.X) * Traversal.Scale.TileSize;
            float deltaY = (y - landmark.Center.Y) * Traversal.Scale.TileSize;
            if (deltaX * deltaX + deltaY * deltaY <= landmark.Radius * landmark.Radius) return landmark;
        }
        return null;
    }
    public WorldSite? SiteAt(int x, int y)
    {
        if ((ReservationAt(x, y) & GameplayReservation.OptionalSite) == 0) return null;
        foreach (var site in Sites)
        {
            float deltaX = (x - site.Center.X) * Traversal.Scale.TileSize;
            float deltaY = (y - site.Center.Y) * Traversal.Scale.TileSize;
            if (deltaX * deltaX + deltaY * deltaY <= site.Radius * site.Radius) return site;
        }
        return null;
    }
    public WorldEncounter? EncounterAt(int x, int y)
    {
        if ((ReservationAt(x, y) & (GameplayReservation.Arena | GameplayReservation.OptionalSite)) == 0) return null;
        foreach (var encounter in Encounters)
        {
            float deltaX = (x - encounter.Center.X) * Traversal.Scale.TileSize;
            float deltaY = (y - encounter.Center.Y) * Traversal.Scale.TileSize;
            if (deltaX * deltaX + deltaY * deltaY <= encounter.ClearRadius * encounter.ClearRadius) return encounter;
        }
        return null;
    }
    internal ReadOnlySpan<GameplayReservation> Reservations => _reservations;
    internal ReadOnlySpan<WorldTileCollision> Collision => _collision;

    internal ObstacleKeepOutField GetObstacleKeepOut() => LazyInitializer.EnsureInitialized(ref _obstacleKeepOut, () =>
        ObstacleKeepOutField.Build(Traversal, ObstacleProtection.Build(Regions, Reservations, Routes, RoadNetwork, Landmarks,
            Sites, Encounters, CancellationToken.None)));
}

public sealed class GameplayGenerationException(string reason) : InvalidOperationException(reason);
