namespace ProceduralWorld.Core.World.Gameplay;

public sealed class TraversalMap
{
    private readonly ushort[] _clearance;

    internal TraversalMap(WorldMap terrain, GameplayProfile profile, WorldScale scale, ushort[] clearance, TerrainTraversalRules rules)
    {
        Terrain = terrain;
        Profile = profile;
        Scale = scale;
        _clearance = clearance;
        Rules = rules;
    }

    public WorldMap Terrain { get; }
    public GameplayProfile Profile { get; }
    public WorldScale Scale { get; }
    internal TerrainTraversalRules Rules { get; }

    public float TerrainSpeedMultiplierAt(int x, int y) => Terrain.InBounds(x, y) ? Rules.Multiplier(Terrain[x, y].Biome) : 0f;

    public float ClearanceAt(int x, int y) => Terrain.InBounds(x, y)
        ? Math.Max(0f, _clearance[y * Terrain.Width + x] - 0.5f) * Scale.TileSize
        : 0f;

    public bool CanOccupy(int x, int y) => CanOccupy(x, y, Profile.PlayerRadius);

    public bool CanOccupy(int x, int y, float radius) =>
        float.IsFinite(radius) && radius > 0f && Terrain.InBounds(x, y) && ClearanceAt(x, y) >= radius;

    public bool CanStep(TilePosition from, TilePosition to) => CanStep(from, to, Profile.PlayerRadius);

    public bool CanStep(TilePosition from, TilePosition to, float radius)
    {
        if (!CanOccupy(from.X, from.Y, radius) || !CanOccupy(to.X, to.Y, radius)) return false;
        int deltaX = to.X - from.X;
        int deltaY = to.Y - from.Y;
        if (Math.Abs(deltaX) > 1 || Math.Abs(deltaY) > 1 || (deltaX == 0 && deltaY == 0)) return false;
        return deltaX == 0 || deltaY == 0 ||
            (CanOccupy(from.X + deltaX, from.Y, radius) && CanOccupy(from.X, from.Y + deltaY, radius));
    }

    internal ReadOnlySpan<ushort> ClearanceSteps => _clearance;
}

public static class TraversalPlanner
{
    public static TraversalMap Build(WorldMap terrain, GameplayProfile profile, CancellationToken cancellationToken = default)
        => Build(terrain, profile, false, false, default, cancellationToken);

    internal static TraversalMap BuildForFoundations(WorldMap terrain, GameplayProfile profile, CancellationToken cancellationToken)
        => Build(terrain, profile, false, true, default, cancellationToken);

    internal static TraversalMap BuildWithoutCliffs(WorldMap terrain, GameplayProfile profile, CancellationToken cancellationToken)
        => Build(terrain, profile, false, false, default, cancellationToken, includeCliffs: false);

    internal static TraversalMap BuildForRoadConstruction(WorldMap terrain, GameplayProfile profile, CancellationToken cancellationToken)
        => Build(terrain, profile, true, false, default, cancellationToken);

    internal static TraversalMap BuildWithObstacles(WorldMap terrain, GameplayProfile profile,
        ReadOnlyMemory<WorldTileCollision> collision, CancellationToken cancellationToken)
        => Build(terrain, profile, false, false, collision, cancellationToken);

    private static TraversalMap Build(WorldMap terrain, GameplayProfile profile, bool bridgeRivers, bool foundationsOnly,
        ReadOnlyMemory<WorldTileCollision> collision, CancellationToken cancellationToken, bool includeCliffs = true)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        ArgumentNullException.ThrowIfNull(profile);
        if (!collision.IsEmpty && collision.Length != terrain.TileCount)
            throw new ArgumentException("Collision dimensions do not match the terrain.", nameof(collision));
        WorldScale scale = profile.GetScale(terrain);
        var clearance = BuildClearanceSteps(terrain.Width, terrain.Height, IsBlocked, edgesBlock: true, cancellationToken);
        return new TraversalMap(terrain, profile, scale, clearance, TerrainTraversalRules.Current);

        bool IsBlocked(int index)
        {
            if (!collision.IsEmpty && (collision.Span[index] & WorldTileCollision.BlocksWalking) != 0) return true;
            if (includeCliffs && terrain.Options.Terraces is not null && terrain.IsCliff(index % terrain.Width, index / terrain.Width)) return true;
            var biome = terrain.Tiles[index].Biome;
            if (foundationsOnly) return !TerrainTraversalRules.Current.AllowsSiteOrLanding(biome);
            return !TerrainTraversalRules.Current.CanWalk(biome) && !(bridgeRivers && biome == BiomeId.River);
        }
    }

    internal static ushort[] BuildClearanceSteps(int width, int height, Func<int, bool> isBlocked, bool edgesBlock,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clearance = new ushort[width * height];

        for (int row = 0; row < height; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int column = 0; column < width; column++)
            {
                int index = row * width + column;
                if (isBlocked(index)) continue;
                int distance = edgesBlock
                    ? Math.Min(Math.Min(column + 1, width - column), Math.Min(row + 1, height - row))
                    : ushort.MaxValue;
                if (column > 0) distance = Math.Min(distance, clearance[index - 1] + 1);
                if (row > 0)
                {
                    distance = Math.Min(distance, clearance[index - width] + 1);
                    if (column > 0) distance = Math.Min(distance, clearance[index - width - 1] + 1);
                    if (column + 1 < width) distance = Math.Min(distance, clearance[index - width + 1] + 1);
                }
                clearance[index] = (ushort)distance;
            }
        }

        for (int row = height - 1; row >= 0; row--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int column = width - 1; column >= 0; column--)
            {
                int index = row * width + column;
                int distance = clearance[index];
                if (distance == 0) continue;
                if (column + 1 < width) distance = Math.Min(distance, clearance[index + 1] + 1);
                if (row + 1 < height)
                {
                    distance = Math.Min(distance, clearance[index + width] + 1);
                    if (column > 0) distance = Math.Min(distance, clearance[index + width - 1] + 1);
                    if (column + 1 < width) distance = Math.Min(distance, clearance[index + width + 1] + 1);
                }
                clearance[index] = (ushort)distance;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return clearance;
    }
}
