namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class ObstacleCandidatePlanner
{
    private static readonly ScatterRange AnyDistance = new(0f, float.PositiveInfinity);

    internal static List<ObstacleCandidate> Build(RegionMap regions, ReadOnlyMemory<GameplayReservation> reservations,
        IReadOnlyList<ScatterRule> rules, ulong seed, CancellationToken cancellationToken)
    {
        var terrain = regions.Traversal.Terrain;
        var scale = regions.Traversal.Scale;
        if (reservations.Length != terrain.TileCount)
            throw new ArgumentException("Reservation dimensions do not match the terrain.", nameof(reservations));
        cancellationToken.ThrowIfCancellationRequested();

        ushort[]? waterSteps = null;
        ushort[]? roadSteps = null;
        var result = new List<ObstacleCandidate>();
        foreach (var rule in rules)
        {
            for (int layerIndex = 0; layerIndex < rule.Layers.Count; layerIndex++)
            {
                StructureTemplate? structure = null;
                ArchetypeScatterLayer layer;
                if (rule.Layers[layerIndex] is StructureScatterLayer structureLayer)
                {
                    structure = StructureCatalogue.BuiltIn[structureLayer.StructureId];
                    layer = new([new(structure.Archetype, 1f)], MathF.Sqrt(10000f / structureLayer.Per10000SquareUnits),
                        1f, 1f, AnyDistance, new(0f, 1f), AnyDistance, AnyDistance);
                }
                else
                {
                    layer = (ArchetypeScatterLayer)rule.Layers[layerIndex];
                }
                if (layer.DistanceToWater != AnyDistance)
                    waterSteps ??= TraversalPlanner.BuildClearanceSteps(terrain.Width, terrain.Height,
                        index => Biomes.Get(terrain.Tiles[index].Biome).IsWater, edgesBlock: false, cancellationToken);
                if (layer.DistanceToRoad != AnyDistance)
                    roadSteps ??= TraversalPlanner.BuildClearanceSteps(terrain.Width, terrain.Height,
                        index => IsRoad(reservations.Span[index]), edgesBlock: false, cancellationToken);

                var grid = new ObstacleScatterGrid(rule.Id, layerIndex, layer, scale.Width, scale.Height, seed);
                for (int y = 0; y < grid.Rows; y++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    for (int x = 0; x < grid.Columns; x++)
                    {
                        if (grid.Sample(x, y) is not { } candidate) continue;
                        int tileX = (int)(candidate.WorldX / scale.TileSize);
                        int tileY = (int)(candidate.WorldY / scale.TileSize);
                        ushort regionId = regions.RegionAt(tileX, tileY);
                        if (regionId == 0 || rule.RegionTheme is { } theme && regions.Regions[regionId - 1].Theme != theme)
                            continue;
                        int index = terrain.Index(tileX, tileY);
                        var tile = terrain.Tiles[index];
                        if (!rule.Biomes.Contains(tile.Biome) || !rule.Danger.Contains(tile.Danger) ||
                            !layer.Slope.Contains(tile.Slope / scale.TileSize) || !layer.Moisture.Contains(tile.Moisture) ||
                            !layer.DistanceToWater.Contains(Distance(waterSteps, index, scale.TileSize)) ||
                            !layer.DistanceToRoad.Contains(Distance(roadSteps, index, scale.TileSize))) continue;
                        if (tile.Biome is BiomeId.Stream or BiomeId.ShallowWater && regions.Traversal.Rules.CanWalk(tile.Biome))
                            candidate = candidate with { OnWalkableWater = true };
                        result.Add(structure is null ? candidate : candidate with { Structure = structure, Scale = 1f });
                    }
                }
            }
        }
        return result;
    }

    private static bool IsRoad(GameplayReservation flags) =>
        (flags & (GameplayReservation.PrimaryRoute | GameplayReservation.AlternateRoute | GameplayReservation.NetworkRoad)) != 0;

    private static float Distance(ushort[]? distance, int index, float tileSize)
    {
        int steps = distance?[index] ?? ushort.MaxValue;
        return steps == ushort.MaxValue ? float.PositiveInfinity : Math.Max(0f, steps - 0.5f) * tileSize;
    }
}
