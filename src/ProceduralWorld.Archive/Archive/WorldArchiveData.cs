using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.Archive;

/// <summary>A decoded archive and its recorded gameplay metadata.</summary>
public sealed class WorldArchiveData
{
    public WorldArchiveManifest Manifest { get; }
    public WorldMap Map { get; }
    public GameplayMetadataDto? Gameplay { get; }
    public WorldHydrology? Hydrology { get; }
    public IReadOnlyDictionary<(int X, int Y), WorldArchiveChunk> Chunks { get; }
    public TerrainTraversalRules TraversalRules { get; }
    public WorldArchiveCatalogueSnapshot? CatalogueSnapshot { get; }
    public IReadOnlyList<WorldArchivePlacedObject> Objects { get; }
    public ReadOnlyMemory<WorldTileCollision> Collision => CollisionArray;
    internal WorldTileCollision[]? CollisionArray { get; }

    internal WorldArchiveData(WorldArchiveManifest manifest, WorldMap map, GameplayMetadataDto? gameplay,
        WorldHydrology? hydrology, IReadOnlyDictionary<(int X, int Y), WorldArchiveChunk> chunks,
        TerrainTraversalRules traversalRules, WorldArchiveCatalogueSnapshot? catalogueSnapshot,
        WorldTileCollision[]? collision, IReadOnlyList<WorldArchivePlacedObject> objects)
    {
        Manifest = manifest;
        Map = map;
        Gameplay = gameplay;
        Hydrology = hydrology;
        Chunks = chunks;
        TraversalRules = traversalRules;
        CatalogueSnapshot = catalogueSnapshot;
        CollisionArray = collision;
        Objects = objects;
    }
}
