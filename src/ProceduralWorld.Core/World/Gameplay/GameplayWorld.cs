namespace ProceduralWorld.Core.World.Gameplay;

[Flags]
public enum GameplayReservation : byte
{
    None = 0,
    PrimaryRoute = 1,
    AlternateRoute = 2,
    Arena = 4,
    NoSpawn = 8,
    Crossing = 16,
    Starter = 32,
}

public sealed record WorldLandmark(string Name, TilePosition Center, float Radius, IReadOnlyList<TilePosition> Entrances);

public sealed record GameplayQualityReport(
    int WalkableTiles,
    int PlayableTiles,
    int DisconnectedAreas,
    int RegionCount,
    int CrossingCount,
    float MinimumRouteClearance,
    float ArenaClearance,
    float StarterDanger);

public sealed class GameplayWorld
{
    private readonly byte[] _reservations;

    internal GameplayWorld(
        RegionMap regions,
        TilePosition entry,
        WorldLandmark landmark,
        WorldRoute[] routes,
        List<WorldCrossing> crossings,
        byte[] reservations,
        GameplayQualityReport quality)
    {
        Regions = regions;
        Entry = entry;
        Landmark = landmark;
        Routes = Array.AsReadOnly(routes);
        Crossings = crossings.AsReadOnly();
        _reservations = reservations;
        Quality = quality;
    }

    public const int LayoutVersion = 1;
    public WorldMap Terrain => Regions.Traversal.Terrain;
    public GameplayProfile Profile => Regions.Traversal.Profile;
    public TraversalMap Traversal => Regions.Traversal;
    public RegionMap Regions { get; }
    public TilePosition Entry { get; }
    public WorldLandmark Landmark { get; }
    public IReadOnlyList<WorldRoute> Routes { get; }
    public IReadOnlyList<WorldCrossing> Crossings { get; }
    public GameplayQualityReport Quality { get; }
    public GameplayReservation ReservationAt(int x, int y) => Terrain.InBounds(x, y)
        ? (GameplayReservation)_reservations[y * Terrain.Width + x] : GameplayReservation.None;
    public bool CanSpawnAt(int x, int y) => Traversal.CanOccupy(x, y) && Regions.RegionAt(x, y) != 0 &&
        (ReservationAt(x, y) & GameplayReservation.NoSpawn) == 0;
    internal ReadOnlySpan<byte> Reservations => _reservations;
}

public sealed class GameplayGenerationException(string reason) : InvalidOperationException(reason);