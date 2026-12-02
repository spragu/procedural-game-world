using System.IO.Compression;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Archive;

/// <summary>Reconstructs the generator's gameplay model from verified archive data.</summary>
public static class WorldArchiveReader
{
    public static WorldArchivePackage ReadFromFile(string filePath, WorldArchiveReadOptions? options = null,
        CancellationToken cancellationToken = default) =>
        BuildPackage(WorldArchiveDataReader.ReadFromFile(filePath, options, cancellationToken), cancellationToken);

    public static WorldArchivePackage Read(Stream inputStream, WorldArchiveReadOptions? options = null,
        CancellationToken cancellationToken = default) =>
        BuildPackage(WorldArchiveDataReader.Read(inputStream, options, cancellationToken), cancellationToken);

    public static WorldArchiveChunk ReadChunk(ZipArchive archive, WorldArchiveManifest manifest, int chunkX, int chunkY,
        bool validateChecksum = true) =>
        WorldArchiveDataReader.ReadChunk(archive, manifest, chunkX, chunkY, validateChecksum);

    private static WorldArchivePackage BuildPackage(WorldArchiveData data, CancellationToken cancellationToken)
    {
        var map = data.Map;
        GameplayWorld? gameplayWorld = null;
        if (!data.Manifest.Layers.RuntimeOnly && data.Gameplay is { } metadata)
        {
            var clearance = new ushort[map.TileCount];
            var areas = new int[map.TileCount];
            var regions = new ushort[map.TileCount];
            var reservations = new GameplayReservation[map.TileCount];
            foreach (var chunk in data.Chunks.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var gameplay = chunk.Gameplay!;
                for (int row = 0; row < chunk.Height; row++)
                {
                    int from = row * chunk.Width;
                    int to = (chunk.TileY + row) * map.Width + chunk.TileX;
                    gameplay.ClearanceSteps.AsSpan(from, chunk.Width).CopyTo(clearance.AsSpan(to, chunk.Width));
                    gameplay.ConnectedAreas.AsSpan(from, chunk.Width).CopyTo(areas.AsSpan(to, chunk.Width));
                    gameplay.Regions.AsSpan(from, chunk.Width).CopyTo(regions.AsSpan(to, chunk.Width));
                    gameplay.Reservations.AsSpan(from, chunk.Width).CopyTo(reservations.AsSpan(to, chunk.Width));
                }
            }

            var profile = data.Manifest.Options.Gameplay!;
            var scale = profile.GetScale(map);
            var traversal = new TraversalMap(map, profile, scale, clearance, data.TraversalRules);
            var connectivity = new ConnectivityMap(traversal, areas, metadata.ConnectedAreas);
            var regionMap = new RegionMap(traversal, connectivity, metadata.PlayableAreaId, regions, metadata.Regions);
            var obstacles = RestoreObstacles(data);

            gameplayWorld = new GameplayWorld(regionMap, metadata.Entry, metadata.Landmark, metadata.Routes.ToArray(),
                metadata.Crossings, reservations,
                metadata.Quality with { CrossingSpacing = CrossingSpacingReport.Measure(map, scale.TileSize, cancellationToken) },
                metadata.Landmarks.ToArray(), metadata.Sites.ToArray(), metadata.Encounters.ToArray(),
                metadata.RoadNetwork, data.CollisionArray, obstacles);
        }

        return new WorldArchivePackage(data.Manifest, map, gameplayWorld, data.Hydrology, data.Chunks)
        {
            TraversalRules = data.TraversalRules,
            CatalogueSnapshot = data.CatalogueSnapshot,
            ParcelPlan = data.Gameplay?.ParcelPlan,
            RuntimeGameplay = data.Manifest.Layers.RuntimeOnly ? data.Gameplay : null,
            RuntimeCollision = data.Manifest.Layers.RuntimeOnly ? data.Collision : default,
        };
    }

    private static WorldObstacle[]? RestoreObstacles(WorldArchiveData data)
    {
        if (data.Objects.Count == 0) return null;

        return data.Objects.Select(placement =>
        {
            var item = placement.Record;
            var definition = placement.Archetype;
            return new WorldObstacle(definition.Id, item.WorldX, item.WorldZ, item.Scale, item.Variant,
                item.RotationDegrees, WorldArchiveObjects.CollisionFor(definition));
        }).ToArray();
    }
}
