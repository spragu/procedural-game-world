namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal sealed record ObstaclePlacementResult(WorldTileCollision[] Collision, WorldObstacle[] Obstacles);

internal static class ObstaclePlacement
{
    internal const float LargeActorRadius = 1f;

    internal static float MinimumGap(TraversalMap traversal) =>
        Math.Max(3f, 2f * Math.Max(LargeActorRadius, traversal.Profile.PlayerRadius) + 2f * traversal.Scale.TileSize);

    internal static ObstaclePlacementResult Place(RegionMap regions, GameplayReservation[] reservations,
        IReadOnlyList<ObstacleCandidate> candidates, IReadOnlyList<TilePosition> sightAnchors, CancellationToken cancellationToken,
        ReadOnlyMemory<GameplayReservation> authoredKeepOut = default)
    {
        var traversal = regions.Traversal;
        var terrain = traversal.Terrain;
        var scale = traversal.Scale;
        var keepOut = ObstacleKeepOutField.Build(traversal, reservations, cancellationToken);
        var fairness = new ObstacleFairness(regions, sightAnchors, cancellationToken);
        var originalBlockers = TraversalPlanner.BuildClearanceSteps(terrain.Width, terrain.Height, index =>
        {
            var biome = Biomes.Get(terrain.Tiles[index].Biome);
            return biome.IsWater || NaturalBlocker(index);
        }, edgesBlock: true, cancellationToken);
        ushort[]? walkableWaterBlockers = null;
        var collision = new WorldTileCollision[terrain.TileCount];
        var obstacles = new List<WorldObstacle>();
        var footprint = new List<int>();
        var acceptedCells = new Dictionary<(string Rule, int Layer, int X, int Y), ObstacleCandidate>();
        float gap = MinimumGap(traversal);
        int gapCells = (int)MathF.Ceiling(gap / scale.TileSize);
        bool protectHazards = traversal.Profile.ExtraObstacles.HasFlag(WorldObstacleLayers.SignatureBiomes);

        foreach (var candidate in candidates.OrderByDescending(value => value.Authored).ThenByDescending(value => value.Structure is not null)
                     .ThenBy(value => protectHazards && value.Archetype.Collision == ObstacleCollision.Hazard)
                     .ThenByDescending(value => value.Archetype.Collision is ObstacleCollision.Low or ObstacleCollision.Concealment)
                     .ThenByDescending(FootprintArea).ThenBy(value => value.RuleId, StringComparer.Ordinal)
                     .ThenBy(value => value.LayerIndex).ThenBy(value => value.CellY).ThenBy(value => value.CellX))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((!candidate.Authored && ViolatesSpacing(candidate)) || !ObstacleFootprintRaster.Rasterize(candidate, terrain, scale, footprint)) continue;
            var blockers = candidate.OnWalkableWater
                ? walkableWaterBlockers ??= TraversalPlanner.BuildClearanceSteps(terrain.Width, terrain.Height,
                    NaturalBlocker, edgesBlock: true, cancellationToken)
                : originalBlockers;
            if (candidate.Authored ? AuthoredFootprintIsBlocked() : FootprintIsBlocked(blockers)) continue;

            var flags = FlagsFor(candidate.Archetype.Collision);
            if ((candidate.Authored || candidate.Structure is not null || candidate.OnWalkableWater || candidate.Archetype.Collision == ObstacleCollision.Low) &&
                !StructureConnectivity.PreservesLocalAccess(traversal, footprint, collision, cancellationToken))
                continue;
            if (!fairness.TryReserve(footprint, flags)) continue;
            foreach (int tile in footprint) collision[tile] |= flags;
            if (!candidate.Authored) acceptedCells.Add((candidate.RuleId, candidate.LayerIndex, candidate.CellX, candidate.CellY), candidate);
            obstacles.Add(new(candidate.Archetype.Id, candidate.WorldX, candidate.WorldY, candidate.Scale, candidate.Variant,
                candidate.RotationDegrees, flags));
        }

        return new(collision, obstacles.ToArray());

        bool NaturalBlocker(int index) => !traversal.Rules.CanWalk(terrain.Tiles[index].Biome)
            || terrain.Options.Terraces is not null && terrain.IsCliff(index % terrain.Width, index / terrain.Width);

        bool AuthoredFootprintIsBlocked()
        {
            const GameplayReservation keepClear = GameplayReservation.ObstacleKeepOut | GameplayReservation.NoSpawn;
            foreach (int index in footprint)
            {
                int x = index % terrain.Width;
                int y = index / terrain.Width;
                if (collision[index] != WorldTileCollision.None || !traversal.CanOccupy(x, y) ||
                    !authoredKeepOut.IsEmpty && (authoredKeepOut.Span[index] & keepClear) != 0) return true;
            }
            return false;
        }

        bool FootprintIsBlocked(ushort[] blockers)
        {
            foreach (int index in footprint)
                if (Blocked(index, blockers)) return true;
            return false;
        }

        bool Blocked(int index, ushort[] blockers)
        {
            int x = index % terrain.Width;
            int y = index / terrain.Width;
            // Both objects occupy whole tile squares. Subtract both half-tile extents from the center distance.
            if ((blockers[index] - 1) * scale.TileSize < gap || !keepOut.Allows(x, y, scale.TileSize * 0.5f))
                return true;
            for (int dy = -gapCells; dy <= gapCells; dy++)
                for (int dx = -gapCells; dx <= gapCells; dx++)
                    if (terrain.InBounds(x + dx, y + dy) && collision[terrain.Index(x + dx, y + dy)] != WorldTileCollision.None)
                        return true;
            return false;
        }

        bool ViolatesSpacing(ObstacleCandidate candidate)
        {
            for (int y = candidate.CellY - 1; y <= candidate.CellY + 1; y++)
                for (int x = candidate.CellX - 1; x <= candidate.CellX + 1; x++)
                {
                    if (!acceptedCells.TryGetValue((candidate.RuleId, candidate.LayerIndex, x, y), out var existing)) continue;
                    float dx = candidate.WorldX - existing.WorldX;
                    float dy = candidate.WorldY - existing.WorldY;
                    if (dx * dx + dy * dy < candidate.MinimumSpacing * candidate.MinimumSpacing) return true;
                }
            return false;
        }
    }

    private static float FootprintArea(ObstacleCandidate candidate)
    {
        var footprint = candidate.Archetype.Footprint;
        float area = footprint.Width * footprint.Depth * candidate.Scale * candidate.Scale;
        return footprint.Shape == ObstacleFootprintShape.Circle ? area * (MathF.PI * 0.25f) : area;
    }

    internal static WorldTileCollision FlagsFor(ObstacleCollision collision) => collision switch
    {
        ObstacleCollision.Solid => WorldTileCollision.BlocksWalking | WorldTileCollision.BlocksBullets | WorldTileCollision.BlocksSight,
        ObstacleCollision.Low => WorldTileCollision.BlocksWalking,
        ObstacleCollision.Concealment => WorldTileCollision.BlocksSight,
        _ => WorldTileCollision.None,
    };
}
