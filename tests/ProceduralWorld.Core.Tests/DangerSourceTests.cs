using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class DangerSourceTests
{
    [Fact]
    public void CenteredSourcePreservesTheOriginalTerrain()
    {
        var options = new WorldGenerationOptions { Width = 128, Height = 96 };
        var original = WorldGenerator.Generate(options);
        var centered = WorldGenerator.Generate(options with { DangerSources = [new() { Points = [new(.5f, .5f)] }] });
        Assert.True(original.Tiles.SequenceEqual(centered.Tiles));
    }

    [Fact]
    public void APointAndPolylineCreateSeparateHighDangerAreasAndRoundTrip()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
        {
            Seed = 5, Width = 256, Height = 192, DifficultyStrength = 1f,
            DangerSources =
            [
                new() { Points = [new(.32f, .5f)], Falloff = .14f },
                new() { Points = [new(.67f, .43f), new(.67f, .55f)], Falloff = .14f },
            ],
        });
        var map = result.Map;
        var west = Sample(.32f, .5f);
        var east = Sample(.67f, .5f);
        var between = Sample(.50f, .5f);
        Assert.False(Biomes.Get(west.Biome).IsWater);
        Assert.False(Biomes.Get(east.Biome).IsWater);
        Assert.True(west.Danger > .8f && east.Danger > .8f && between.Danger < .65f,
            $"Expected separate high-danger areas, measured west {west.Danger:F2}, centre {between.Danger:F2}, east {east.Danger:F2}.");

        using var bytes = new MemoryStream();
        WorldArchiveWriter.Write(result, bytes, new() { SchemaVersion = 2 });
        bytes.Position = 0;
        var restored = WorldArchiveReader.Read(bytes);
        Assert.True(restored.VerifyIntegrity(out string? error), error);
        var easternSource = restored.Map.Options.DangerSources![1];
        Assert.Equal(.14f, easternSource.Falloff);
        Assert.Equal(new DangerPoint[] { new(.67f, .43f), new(.67f, .55f) }, easternSource.Points);

        WorldTile Sample(float u, float v) => map[(int)MathF.Round(u * (map.Width - 1)), (int)MathF.Round(v * (map.Height - 1))];
    }
}
