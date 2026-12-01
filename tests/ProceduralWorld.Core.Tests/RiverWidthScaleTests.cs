using ProceduralWorld.Core.World;
using Xunit.Abstractions;

namespace ProceduralWorld.Core.Tests;

public sealed class RiverWidthScaleTests(ITestOutputHelper output)
{
    [Fact]
    public void RiversKeepTheSamePhysicalWidthAtFixedTileSize()
    {
        const float tileSize = 2f;
        float[] extents = [1024f, 2048f, 4096f];
        var widths = new List<(float Extent, float Stream, float River)>();
        foreach (float extent in extents)
        {
            var map = WorldGenerator.Generate(new WorldGenerationOptions
            {
                Size = new WorldSize(extent, extent, tileSize),
            });
            var (streams, rivers) = MeasureChannelWidths(map);
            widths.Add((extent, Median(streams) * tileSize, Median(rivers) * tileSize));
        }

        string measurements = string.Join(", ", widths.Select(width =>
            $"{width.Extent} units: streams {width.Stream}, rivers {width.River}"));
        output.WriteLine(measurements);
        Assert.True(widths.All(width => width.Stream == 2f), measurements);
        Assert.True(widths.All(width => width.River is >= 4f and <= 8f), measurements);
        Assert.True(widths.Select(width => width.River).Distinct().Count() == 1, measurements);
    }

    private static (List<int> Streams, List<int> Rivers) MeasureChannelWidths(WorldMap map)
    {
        // The shorter run through a tile limits the contribution of near-horizontal
        // or near-vertical reaches that follow one of the axes for many tiles.
        var horizontal = new ushort[map.TileCount];
        for (int y = 0; y < map.Height; y++)
        {
            for (int x = 0; x < map.Width;)
            {
                int start = x++;
                BiomeId biome = map[start, y].Biome;
                if (biome is not (BiomeId.Stream or BiomeId.River)) continue;

                while (x < map.Width && map[x, y].Biome == biome) x++;
                horizontal.AsSpan(y * map.Width + start, x - start).Fill((ushort)(x - start));
            }
        }

        var streams = new List<int>();
        var rivers = new List<int>();
        for (int x = 0; x < map.Width; x++)
        {
            for (int y = 0; y < map.Height;)
            {
                int start = y++;
                BiomeId biome = map[x, start].Biome;
                if (biome is not (BiomeId.Stream or BiomeId.River)) continue;

                while (y < map.Height && map[x, y].Biome == biome) y++;
                var result = biome == BiomeId.Stream ? streams : rivers;
                for (int row = start; row < y; row++)
                    result.Add(Math.Min(horizontal[row * map.Width + x], y - start));
            }
        }
        return (streams, rivers);
    }

    private static int Median(List<int> samples)
    {
        Assert.NotEmpty(samples);
        samples.Sort();
        return samples[samples.Count / 2];
    }
}
