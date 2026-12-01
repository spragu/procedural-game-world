namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal sealed class ObstacleFairness
{
    internal const float LandingSightClearance = 12f;
    private const int TierCount = 6;
    private readonly WorldMap _terrain;
    private readonly float _tileSize;
    private readonly IReadOnlyList<TilePosition> _sightAnchors;
    private readonly int[] _remaining = new int[TierCount];

    internal ObstacleFairness(RegionMap regions, IReadOnlyList<TilePosition> sightAnchors, CancellationToken cancellationToken)
    {
        _terrain = regions.Traversal.Terrain;
        _tileSize = regions.Traversal.Scale.TileSize;
        _sightAnchors = sightAnchors;
        var playableTiles = new int[TierCount];
        for (int index = 0; index < _terrain.TileCount; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (regions.Labels[index] != 0) playableTiles[TileTier(index)]++;
        }
        for (int tier = 0; tier < TierCount; tier++)
            _remaining[tier] = (int)Math.Floor(playableTiles[tier] * CoverageLimit((DangerTier)tier));
    }

    internal static double CoverageLimit(DangerTier tier) => tier switch
    {
        DangerTier.Safe => 0.005,
        DangerTier.Low => 0.01,
        DangerTier.Moderate => 0.02,
        DangerTier.High => 0.025,
        DangerTier.Severe => 0.035,
        _ => 0.05,
    };

    internal bool TryReserve(IReadOnlyList<int> footprint, WorldTileCollision collision)
    {
        if (collision == WorldTileCollision.None) return true;
        if (HasCornerPinch(footprint)) return false;

        Span<int> cost = stackalloc int[TierCount];
        cost.Clear();
        foreach (int index in footprint)
        {
            if ((collision & WorldTileCollision.BlocksSight) != 0 && ObstructsSightAnchor(index)) return false;
            int tier = TileTier(index);
            if (++cost[tier] > _remaining[tier]) return false;
        }
        for (int tier = 0; tier < TierCount; tier++) _remaining[tier] -= cost[tier];
        return true;
    }

    private int TileTier(int index) => (int)DangerScale.ToTier(_terrain.Tiles[index].Danger);

    private bool ObstructsSightAnchor(int index)
    {
        int x = index % _terrain.Width;
        int y = index / _terrain.Width;
        foreach (var anchor in _sightAnchors)
        {
            float dx = Math.Max(0f, Math.Abs(x - anchor.X) - 0.5f) * _tileSize;
            float dy = Math.Max(0f, Math.Abs(y - anchor.Y) - 0.5f) * _tileSize;
            if (dx * dx + dy * dy < LandingSightClearance * LandingSightClearance) return true;
        }
        return false;
    }

    private bool HasCornerPinch(IReadOnlyList<int> footprint)
    {
        if (footprint.Count < 2) return false;
        var occupied = footprint.ToHashSet();
        foreach (int index in footprint)
        {
            int x = index % _terrain.Width;
            int y = index / _terrain.Width;
            if (x + 1 == _terrain.Width || occupied.Contains(index + 1)) continue;
            if (y > 0 && occupied.Contains(index - _terrain.Width + 1) && !occupied.Contains(index - _terrain.Width) ||
                y + 1 < _terrain.Height && occupied.Contains(index + _terrain.Width + 1) && !occupied.Contains(index + _terrain.Width))
                return true;
        }
        return false;
    }
}
