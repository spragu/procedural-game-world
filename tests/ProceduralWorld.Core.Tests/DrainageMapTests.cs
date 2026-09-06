using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.Tests;

public sealed class DrainageMapTests
{
    [Fact]
    public void OceanCellsAreTerminalOutletsAndLandStillConservesItsCatchment()
    {
        const int width = 32;
        const int height = 24;
        var elevation = Enumerable.Repeat(0.1f, width * height).ToArray();
        for (int row = 5; row <= 18; row++)
            for (int column = 6; column <= 25; column++)
                elevation[row * width + column] = 0.5f + row * 0.005f;
        elevation[12 * width + 15] = 0.2f;
        var ocean = OceanMask.Build(width, height, elevation, 0.3f, default);

        var drainage = DrainageMap.Build(width, height, elevation, ocean: ocean, seaLevel: 0.3f);

        for (int index = 0; index < elevation.Length; index++)
        {
            if (!ocean[index]) continue;
            Assert.Equal(-1, drainage.Receivers[index]);
            Assert.Equal(0.3f, drainage.SpillElevation[index]);
        }
        Assert.False(ocean[12 * width + 15]);
        Assert.True(drainage.SpillElevation[12 * width + 15] > 0.3f);
        AssertDrainageInvariants(drainage, width, height, ocean);
    }

    [Fact]
    public void EnclosedBasinReachesItsLowestSpillAndThenTheBoundary()
    {
        const int width = 7;
        var elevation = Enumerable.Repeat(0.9f, width * width).ToArray();
        for (int row = 2; row <= 4; row++)
            for (int column = 2; column <= 4; column++)
                elevation[row * width + column] = 0.2f;
        int saddle = width + 3;
        elevation[saddle] = 0.6f;
        elevation[3] = 0.1f;
        var original = (float[])elevation.Clone();

        var drainage = DrainageMap.Build(width, width, elevation);

        Assert.Equal(0.6f, drainage.SpillElevation[3 * width + 3]);
        Assert.Contains(saddle, Trace(drainage, 3 * width + 3));
        Assert.Equal(3, Trace(drainage, 3 * width + 3)[^1]);
        Assert.Equal(original, elevation);
        AssertDrainageInvariants(drainage, width, width);
    }

    [Fact]
    public void TributariesMergeAndAccumulateTheirWholeUpstreamCatchment()
    {
        const int width = 7;
        var elevation = Enumerable.Repeat(20f, width * width).ToArray();
        elevation[6 * width + 3] = 0f;
        elevation[5 * width + 3] = 1f;
        elevation[4 * width + 3] = 2f;
        elevation[3 * width + 3] = 3f;
        elevation[2 * width + 2] = 4f;
        elevation[2 * width + 4] = 4f;
        elevation[width + 1] = 5f;
        elevation[width + 5] = 5f;

        var drainage = DrainageMap.Build(width, width, elevation);

        int junction = 3 * width + 3;
        Assert.Equal(junction, drainage.Receivers[2 * width + 2]);
        Assert.Equal(junction, drainage.Receivers[2 * width + 4]);
        Assert.True(drainage.CatchmentArea[junction] >= 5);
        Assert.True(drainage.CatchmentArea[5 * width + 3] > drainage.CatchmentArea[junction]);
        AssertDrainageInvariants(drainage, width, width);
    }

    [Theory]
    [InlineData(16, 9)]
    [InlineData(1, 9)]
    [InlineData(9, 1)]
    [InlineData(1, 1)]
    public void FlatsAndThinMapsHaveDeterministicAcyclicDrainage(int width, int height)
    {
        var elevation = Enumerable.Repeat(0.4f, width * height).ToArray();
        var first = DrainageMap.Build(width, height, elevation);
        var second = DrainageMap.Build(width, height, elevation);

        Assert.Equal(first.Receivers, second.Receivers);
        Assert.Equal(first.SpillElevation, second.SpillElevation);
        Assert.Equal(first.Order, second.Order);
        Assert.Equal(first.CatchmentArea, second.CatchmentArea);
        AssertDrainageInvariants(first, width, height);
    }

    [Fact]
    public void PreCancelledDrainageDoesNotStart()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var exception = Assert.Throws<OperationCanceledException>(() =>
            DrainageMap.Build(8, 8, new float[64], cancellation.Token));
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    [Fact]
    public void InvalidGridAndNonFiniteElevationsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DrainageMap.Build(0, 4, []));
        Assert.Throws<ArgumentException>(() => DrainageMap.Build(4, 4, new float[4]));
        foreach (int index in new[] { 0, 5 })
        {
            var elevation = new float[16];
            elevation[index] = float.NaN;
            Assert.Throws<ArgumentException>(() => DrainageMap.Build(4, 4, elevation));
        }
    }

    private static List<int> Trace(DrainageMap drainage, int source)
    {
        var path = new List<int>();
        int current = source;
        while (current >= 0)
        {
            Assert.DoesNotContain(current, path);
            path.Add(current);
            current = drainage.Receivers[current];
        }
        return path;
    }

    private static void AssertDrainageInvariants(DrainageMap drainage, int width, int height, bool[]? ocean = null)
    {
        int count = width * height;
        Assert.Equal(Enumerable.Range(0, count), drainage.Order.Order());
        var upstream = Enumerable.Repeat(1, count).ToArray();
        var rank = new int[count];
        for (int position = 0; position < count; position++) rank[drainage.Order[position]] = position;
        int drainedArea = 0;
        for (int index = 0; index < count; index++)
        {
            int receiver = drainage.Receivers[index];
            if (receiver < 0)
            {
                Assert.True(ocean?[index] == true || index % width == 0 || index % width == width - 1 ||
                    index / width == 0 || index / width == height - 1);
                drainedArea += drainage.CatchmentArea[index];
                continue;
            }
            Assert.InRange(Math.Abs(index % width - receiver % width), 0, 1);
            Assert.InRange(Math.Abs(index / width - receiver / width), 0, 1);
            Assert.True(rank[receiver] < rank[index]);
            Assert.True(drainage.SpillElevation[receiver] <= drainage.SpillElevation[index]);
            upstream[receiver] += drainage.CatchmentArea[index];
        }
        Assert.Equal(count, drainedArea);
        Assert.Equal(upstream, drainage.CatchmentArea);
    }
}