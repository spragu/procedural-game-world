namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal sealed class ObstacleKeepOutField(WorldMap terrain, float tileSize, ushort[] steps)
{
    internal const float Margin = 2f;

    internal static ObstacleKeepOutField Build(TraversalMap traversal, ReadOnlyMemory<GameplayReservation> reservations,
        CancellationToken cancellationToken = default)
    {
        var terrain = traversal.Terrain;
        if (reservations.Length != terrain.TileCount)
            throw new ArgumentException("Reservation dimensions do not match the terrain.", nameof(reservations));

        var distance = TraversalPlanner.BuildClearanceSteps(terrain.Width, terrain.Height,
            index => reservations.Span[index] != GameplayReservation.None, edgesBlock: false, cancellationToken);
        return new(terrain, traversal.Scale.TileSize, distance);
    }

    internal float DistanceAt(int x, int y)
    {
        if (!terrain.InBounds(x, y)) return 0f;
        int distance = steps[terrain.Index(x, y)];
        return distance == ushort.MaxValue ? float.PositiveInfinity : Math.Max(0f, distance - 0.5f) * tileSize;
    }

    internal bool Allows(int x, int y, float footprintRadius) => DistanceAt(x, y) >= footprintRadius + Margin;
}
