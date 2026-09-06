using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.Tests;

public sealed class HydrologyPlannerTests
{
    [Fact]
    public void LakeOutletsRemainConnectedToTheOceanThroughTheRiverNetwork()
    {
        const int width = 32;
        const int height = 24;
        var options = new WorldGenerationOptions { Width = width, Height = height, RiverCount = 8, SeaLevel = 0.3f };
        var elevation = Enumerable.Repeat(0.9f, width * height).ToArray();
        for (int column = 0; column < width; column++) elevation[column] = 0.1f;
        for (int row = 6; row < 18; row++)
            for (int column = 10; column < 22; column++)
                elevation[row * width + column] = 0.4f;
        for (int row = 1; row <= 5; row++) elevation[row * width + 16] = 0.35f + row * 0.05f;
        var original = (float[])elevation.Clone();
        var drainage = DrainageMap.Build(width, height, original);
        var bodies = WaterBodyMap.Build(width, height, original, options.SeaLevel, drainage);
        var flow = new byte[elevation.Length];
        var lake = new bool[elevation.Length];

        var result = HydrologyPlanner.Build(options, elevation, Enumerable.Repeat((byte)150, elevation.Length).ToArray(),
            Enumerable.Repeat((ushort)20, elevation.Length).ToArray(), flow, lake, default);

        var basin = Assert.Single(result.Lakes);
        Assert.Equal(144, basin.TileCount);
        Assert.NotEmpty(result.Mouths);
        foreach (var outlet in basin.Outlets)
        {
            int current = outlet.Y * width + outlet.X;
            int steps = 0;
            while (!bodies.Ocean[current])
            {
                Assert.True(steps++ < elevation.Length);
                Assert.True(lake[current] || flow[current] >= 128);
                int receiver = drainage.Receivers[current];
                Assert.True(receiver >= 0);
                if (!lake[current] && !lake[receiver] && !bodies.Ocean[receiver])
                    Assert.True(flow[receiver] >= flow[current]);
                current = receiver;
            }
        }
        Assert.Equal(result.LakeTiles, lake.Count(isLake => isLake));
        Assert.Equal(result.RiverTiles, Enumerable.Range(0, flow.Length).Count(index => flow[index] >= 128 && !lake[index]));
        Assert.All(Enumerable.Range(0, elevation.Length).Where(index => bodies.Ocean[index]),
            index => Assert.Equal(original[index], elevation[index]));
        Assert.True(result.Headwaters.Count <= options.RiverCount);
    }

    [Fact]
    public void RiverFlowDependsOnCatchmentAreaAndReplaysExactly()
    {
        const int width = 64;
        const int height = 40;
        var options = new WorldGenerationOptions { Width = width, Height = height, RiverCount = 12, SeaLevel = 0.3f };
        var original = new float[width * height];
        for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
                original[row * width + column] = 0.2f + row * 0.013f + Math.Abs(column - width / 2) * 0.009f;
        var firstElevation = (float[])original.Clone();
        var secondElevation = (float[])original.Clone();
        var firstFlow = new byte[original.Length];
        var secondFlow = new byte[original.Length];
        var moisture = Enumerable.Repeat((byte)150, original.Length).ToArray();
        var shore = Enumerable.Repeat((ushort)20, original.Length).ToArray();

        var first = HydrologyPlanner.Build(options, firstElevation, (byte[])moisture.Clone(), shore, firstFlow, new bool[original.Length], default);
        var second = HydrologyPlanner.Build(options, secondElevation, (byte[])moisture.Clone(), shore, secondFlow, new bool[original.Length], default);

        Assert.NotEmpty(first.Headwaters);
        Assert.NotEmpty(first.Confluences);
        Assert.Equal(first.Headwaters, second.Headwaters);
        Assert.Equal(first.Mouths, second.Mouths);
        Assert.Equal(first.Confluences, second.Confluences);
        Assert.Equal(firstElevation, secondElevation);
        Assert.Equal(firstFlow, secondFlow);
        Assert.Contains(firstFlow, volume => volume >= 32 && volume < 250);
        Assert.Contains(firstFlow, volume => volume >= 250);
    }
}