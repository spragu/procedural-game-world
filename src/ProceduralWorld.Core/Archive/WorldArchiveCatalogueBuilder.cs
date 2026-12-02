using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Archive;

internal static class WorldArchiveCatalogueBuilder
{
    internal static WorldArchiveCatalogues BuildIndices(bool includeAuthored = false) => new(
        BiomeCatalogue.Entries.Select(entry => new WorldArchiveCatalogueEntry(entry.Id, entry.LegacyIndex)).ToArray(),
        Indexed(Archetypes(includeAuthored).Select(archetype => archetype.Id).Concat(StructureCatalogue.BuiltIn.Keys)),
        Indexed(Enum.GetNames<RegionTheme>()));

    internal static WorldArchiveCatalogueSnapshot BuildSnapshot(TerrainTraversalRules traversal, bool includeAuthored = false)
    {
        var objects = Archetypes(includeAuthored).Select(archetype => FromArchetype(archetype, null))
            .Concat(StructureCatalogue.BuiltIn.Values.Select(template => FromArchetype(template.Archetype,
                new(template.CellSize, template.Width, template.Height, template.OccupiedCells))))
            .OrderBy(definition => definition.Id, StringComparer.Ordinal).ToArray();
        return new(1, WorldArchiveCatalogueSnapshot.TraversalDigest(traversal), objects);
    }

    private static IEnumerable<ObstacleArchetype> Archetypes(bool includeAuthored) => includeAuthored
        ? ObstacleCatalogue.BuiltIn.Values.Concat(ObstacleCatalogue.Authored.Values) : ObstacleCatalogue.BuiltIn.Values;

    private static WorldArchiveCatalogueEntry[] Indexed(IEnumerable<string> ids) =>
        ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select((id, index) => new WorldArchiveCatalogueEntry(id, index)).ToArray();

    private static WorldArchiveObstacleDefinition FromArchetype(ObstacleArchetype archetype, WorldArchiveStructureFootprint? structure) =>
        new(archetype.Id, archetype.Footprint.Shape.ToString().ToLowerInvariant(), archetype.Footprint.Width,
            archetype.Footprint.Depth, archetype.Collision.ToString().ToLowerInvariant(), archetype.Height.ToString().ToLowerInvariant(),
            archetype.Tags, archetype.Variants, archetype.Rotation == ObstacleRotation.QuarterTurns
                ? "quarter-turns" : archetype.Rotation.ToString().ToLowerInvariant(), structure);
}
