using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class ElevationSmoothingTests
{
    [Theory]
    [InlineData(64, 1)]
    [InlineData(512, 1)]
    [InlineData(1024, 2)]
    [InlineData(2048, 5)]
    [InlineData(4096, 11)]
    public void SmoothingVarianceScalesWithWorldResolution(int dimension, int radius)
    {
        Assert.Equal(radius, ElevationSmoothing.RadiusFor(dimension, dimension));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void SlidingWindowMatchesAClampedBoxWithTheExistingBlend(int radius)
    {
        const int width = 16;
        const int height = 12;
        var random = new Random(541);
        var original = Enumerable.Range(0, width * height).Select(_ => random.NextSingle()).ToArray();
        var actual = (float[])original.Clone();

        ElevationSmoothing.Apply(actual, new float[actual.Length], width, height, radius, default);

        for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
            {
                double sum = 0;
                for (int deltaY = -radius; deltaY <= radius; deltaY++)
                    for (int deltaX = -radius; deltaX <= radius; deltaX++)
                        sum += original[Math.Clamp(row + deltaY, 0, height - 1) * width + Math.Clamp(column + deltaX, 0, width - 1)];
                int index = row * width + column;
                float expected = original[index] + ((float)(sum / ((radius * 2 + 1) * (radius * 2 + 1))) - original[index]) * 0.55f;
                Assert.InRange(Math.Abs(actual[index] - expected), 0f, 0.0000002f);
            }
    }

    [Fact]
    public void SmoothingReusesScratchAndOnlyAllocatesAColumnAccumulator()
    {
        var elevation = Enumerable.Repeat(0.4f, 256 * 128).ToArray();
        var scratch = new float[elevation.Length];
        long before = GC.GetAllocatedBytesForCurrentThread();

        ElevationSmoothing.Apply(elevation, scratch, 256, 128, 5, default);

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 4096);
        Assert.All(elevation, value => Assert.Equal(0.4f, value, 6));
    }

    [Fact]
    public void CancellationPreservesTheInputBeforeStarting()
    {
        var elevation = Enumerable.Repeat(0.4f, 16 * 16).ToArray();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => ElevationSmoothing.Apply(elevation, new float[elevation.Length],
            16, 16, 2, cancellation.Token));
        Assert.All(elevation, value => Assert.Equal(0.4f, value));
    }
}