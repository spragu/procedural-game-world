using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Archive;

internal static class WorldArchiveObjectBuilder
{
    public static Dictionary<(int X, int Y), List<WorldArchiveObject>> GroupByChunk(WorldMap map, GameplayWorld gameplay,
        WorldArchiveCatalogueSnapshot snapshot, WorldArchiveCatalogues catalogues, int chunkSize,
        CancellationToken cancellationToken)
    {
        var definitions = snapshot.IndexObstacles(catalogues);
        var indices = catalogues.ObstacleArchetypes.ToDictionary(entry => entry.Id, entry => checked((ushort)entry.Index),
            StringComparer.Ordinal);
        var chunks = new Dictionary<(int X, int Y), List<WorldArchiveObject>>();
        foreach (var obstacle in gameplay.Obstacles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!indices.TryGetValue(obstacle.ArchetypeId, out ushort index))
                throw new InvalidDataException($"Object uses undeclared archetype '{obstacle.ArchetypeId}'.");
            if (obstacle.Collision != WorldArchiveObjects.CollisionFor(definitions[index]))
                throw new InvalidDataException($"Object uses mismatched collision for archetype '{obstacle.ArchetypeId}'.");
            int x = WorldArchiveObjects.ChunkCoordinate(obstacle.WorldX, map.Scale.TileSize, chunkSize);
            int y = WorldArchiveObjects.ChunkCoordinate(obstacle.WorldY, map.Scale.TileSize, chunkSize);
            if (x < 0 || x > (map.Width - 1) / chunkSize || y < 0 || y > (map.Height - 1) / chunkSize)
                throw new InvalidDataException($"Object of archetype '{obstacle.ArchetypeId}' is outside the archive.");
            if (!chunks.TryGetValue((x, y), out var items))
                chunks.Add((x, y), items = []);
            ulong id = WorldArchiveObjects.ComputeId(obstacle.ArchetypeId, obstacle.WorldX, obstacle.WorldY);
            items.Add(new(id, index, obstacle.WorldX, obstacle.WorldY, obstacle.RotationDegrees, obstacle.Scale,
                checked((ushort)obstacle.Variant)));
        }

        WorldArchiveObjects.RequireMatchingCollision(map, gameplay.Collision, chunks.Values.SelectMany(items => items),
            definitions, cancellationToken);
        foreach (var items in chunks.Values)
            items.Sort((left, right) => left.StableId.CompareTo(right.StableId));
        return chunks;
    }
}
