using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Tests;

public sealed class ScatterCatalogueTests
{
    [Fact]
    public void LoadsTheReviewedTemperateForestRule()
    {
        var rule = ScatterCatalogue.BuiltIn.Single(value => value.Id == "temperate-forest");
        Assert.Collection(rule.Biomes, biome => Assert.Equal(BiomeId.TemperateForest, biome),
            biome => Assert.Equal(BiomeId.BorealForest, biome));
        Assert.Null(rule.RegionTheme);
        Assert.Equal(new(0f, 1f), rule.Danger);
        Assert.Collection(rule.Layers,
            value =>
            {
                var layer = Assert.IsType<ArchetypeScatterLayer>(value);
                Assert.Equal(4.5f, layer.MinimumSpacing);
                Assert.Equal(40f, layer.PatchWavelength);
                Assert.Equal(0.58f, layer.PatchCoverage);
                Assert.Equal(new(0f, 0.012f), layer.Slope);
                Assert.Equal(3f, layer.Archetypes.Single(item => item.Archetype.Id == "oak").Weight);
                Assert.Equal(2f, layer.Archetypes.Single(item => item.Archetype.Id == "birch").Weight);
                Assert.Equal(1f, layer.Archetypes.Single(item => item.Archetype.Id == "mossy-boulder").Weight);
            },
            value => Assert.Equal(new StructureScatterLayer("fallen-log-cluster", 0.4f), value));
    }

    [Fact]
    public void ReadsOptionalFiltersAndRejectsUnknownArchetypes()
    {
        const string yaml = """
            biomes: [BorealForest]
            regionTheme: RootboundArchive
            danger: { min: 0.2, max: 0.7 }
            layers:
              - archetypes: { oak: 1 }
                spacing: 4.5
                patch: { wavelength: 40, coverage: 0.58 }
                moisture: { min: 0.3 }
                distanceToWater: { min: 2, max: 8 }
                distanceToRoad: { max: 5 }
            """;
        string name = $"filtered-forest-{Guid.NewGuid():N}.yaml";
        string path = Path.Combine(Path.GetTempPath(), name);
        try
        {
            File.WriteAllText(path, yaml);
            var rule = ScatterCatalogue.LoadFile(path);
            Assert.Equal(RegionTheme.RootboundArchive, rule.RegionTheme);
            Assert.Equal(new(0.2f, 0.7f), rule.Danger);
            var layer = Assert.IsType<ArchetypeScatterLayer>(Assert.Single(rule.Layers));
            Assert.Equal(new(0.3f, 1f), layer.Moisture);
            Assert.Equal(new(2f, 8f), layer.DistanceToWater);
            Assert.Equal(new(0f, 5f), layer.DistanceToRoad);
            Assert.False(layer.DistanceToRoad.Contains(6f));

            File.WriteAllText(path, yaml.Replace("oak: 1", "unknown: 1", StringComparison.Ordinal));
            var error = Assert.Throws<InvalidDataException>(() => ScatterCatalogue.LoadFile(path));
            Assert.Contains(name, error.Message);
            Assert.Contains("Unknown obstacle archetype 'unknown'", error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
