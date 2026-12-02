using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class RuntimeArchiveTests
{
    [Fact]
    public void RuntimeExportKeepsServerInputsAndOmitsSimulationPlanes()
    {
        var result = WorldRecipe.CreateDungeon("runtime-test", 2026, DungeonLayout.Rooms).Generate();
        using var bytes = new MemoryStream();
        WorldArchiveWriter.Write(result, bytes, new WorldArchiveExportOptions
        {
            SchemaVersion = 2,
            RuntimeOnly = true,
            ParcelAreas = (256, 64),
        });
        bytes.Position = 0;
        var decoded = WorldArchiveDataReader.Read(bytes);
        Assert.True(decoded.Manifest.Layers.RuntimeOnly);
        Assert.Null(decoded.Manifest.Layers.GameplayPlanes);
        Assert.Equal(new[] { "biome", "danger", "displayElevation" },
            decoded.Manifest.Layers.TerrainPlanes!.Select(plane => plane.Name));
        Assert.Equal(result.Gameplay!.Entry, decoded.Gameplay!.Entry);
        Assert.Equal(result.Gameplay.Encounters.Select(encounter => encounter.Id),
            decoded.Gameplay.Encounters.Select(encounter => encounter.Id));
        Assert.NotNull(decoded.Gameplay.ParcelPlan);
        Assert.Equal(result.Gameplay.Obstacles.Count, decoded.Objects.Count);
        Assert.True(result.Gameplay.Collision.SequenceEqual(decoded.Collision.Span));
        Assert.All(decoded.Chunks.Values, chunk => Assert.Null(chunk.Gameplay));
        for (int index = 0; index < result.Map.TileCount; index++)
        {
            var source = result.Map.Tiles[index];
            var runtime = decoded.Map.Tiles[index];
            Assert.Equal(source.Biome, runtime.Biome);
            Assert.Equal(source.DangerSample, runtime.DangerSample);
            Assert.Equal(source.ElevationSample >> 8, runtime.ElevationSample >> 8);
        }
    }
}
