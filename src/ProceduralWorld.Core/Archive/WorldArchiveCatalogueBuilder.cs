using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Archive;

internal static class WorldArchiveCatalogueBuilder
{
    internal static WorldArchiveCatalogues BuildIndices(GameplayProfile? profile = null, bool dungeon = false) => new(
        BiomeCatalogue.Entries.Where(entry => BiomeCatalogue.FromLegacyIndex((byte)entry.LegacyIndex) switch
            {
                BiomeId.DungeonWall => dungeon,
                { } biome when BiomeCatalogue.IsSignature(biome) => profile?.ExtraObstacles.HasFlag(WorldObstacleLayers.SignatureBiomes) == true,
                _ => true,
            })
            .Select(entry => new WorldArchiveCatalogueEntry(entry.Id, entry.LegacyIndex)).ToArray(),
        Indexed(Archetypes(profile).Select(archetype => archetype.Id).Concat(StructureCatalogue.BuiltIn.Keys)),
        Indexed(Enum.GetNames<RegionTheme>()));

    internal static WorldArchiveCatalogueSnapshot BuildSnapshot(TerrainTraversalRules traversal, GameplayProfile? profile = null)
    {
        var objects = Archetypes(profile).Select(archetype => FromArchetype(archetype, null))
            .Concat(StructureCatalogue.BuiltIn.Values.Select(template => FromArchetype(template.Archetype,
                new(template.CellSize, template.Width, template.Height, template.OccupiedCells))))
            .OrderBy(definition => definition.Id, StringComparer.Ordinal).ToArray();
        return new(1, WorldArchiveCatalogueSnapshot.TraversalDigest(traversal), objects);
    }

    private static IEnumerable<ObstacleArchetype> Archetypes(GameplayProfile? profile)
    {
        var archetypes = ObstacleCatalogue.BuiltIn.Values;
        if (profile is not null && (profile.UseAuthoredTemplates || profile.ArenaCoverTemplate is not null))
            archetypes = archetypes.Concat(ObstacleCatalogue.Authored.Values);
        if (profile?.ExtraObstacles.HasFlag(WorldObstacleLayers.Low) == true)
            archetypes = archetypes.Concat(ObstacleCatalogue.Low.Values);
        if (profile?.ExtraObstacles.HasFlag(WorldObstacleLayers.Concealment) == true)
            archetypes = archetypes.Concat(ObstacleCatalogue.Concealment.Values);
        if (profile?.ExtraObstacles.HasFlag(WorldObstacleLayers.Hazards) == true)
            archetypes = archetypes.Concat(ObstacleCatalogue.Hazards.Values);
        if (profile?.ExtraObstacles.HasFlag(WorldObstacleLayers.SignatureBiomes) == true)
            archetypes = archetypes.Concat(ObstacleCatalogue.Signature.Values);
        return archetypes;
    }

    private static WorldArchiveCatalogueEntry[] Indexed(IEnumerable<string> ids) =>
        ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select((id, index) => new WorldArchiveCatalogueEntry(id, index)).ToArray();

    private static WorldArchiveObstacleDefinition FromArchetype(ObstacleArchetype archetype, WorldArchiveStructureFootprint? structure) =>
        new(archetype.Id, archetype.Footprint.Shape.ToString().ToLowerInvariant(), archetype.Footprint.Width,
            archetype.Footprint.Depth, archetype.Collision.ToString().ToLowerInvariant(), archetype.Height.ToString().ToLowerInvariant(),
            archetype.Tags, archetype.Variants, archetype.Rotation == ObstacleRotation.QuarterTurns
                ? "quarter-turns" : archetype.Rotation.ToString().ToLowerInvariant(), structure)
        { TerrainEffectId = archetype.TerrainEffectId };
}
