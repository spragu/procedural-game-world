using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.Tests;

public sealed class WaterBodyMapTests
{
    [Fact]
    public void BasinDiscoveryAllocatesLayersRatherThanOneObjectPerScannedTile()
    {
        const int width = 256;
        var elevation = Enumerable.Repeat(0.6f, width * width).ToArray();
        elevation[128 * width + 128] = 0.5f;
        var drainage = DrainageMap.Build(width, width, elevation);
        long before = GC.GetAllocatedBytesForCurrentThread();

        var bodies = WaterBodyMap.Build(width, width, elevation, 0.3f, drainage);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Single(bodies.Lakes);
        Assert.True(allocated < elevation.Length * 16L, $"Lake discovery allocated {allocated} bytes for {elevation.Length} cells.");
    }

    [Fact]
    public void BelowSeaLevelDoesNotMakeAnEnclosedBasinAnOcean()
    {
        const int width = 9;
        var elevation = Enumerable.Repeat(0.8f, width * width).ToArray();
        for (int index = 0; index < elevation.Length; index++)
            if (index % width == 0 || index % width == width - 1 || index / width == 0 || index / width == width - 1)
                elevation[index] = 0.1f;
        for (int row = 3; row <= 5; row++)
            for (int column = 3; column <= 5; column++)
                elevation[row * width + column] = 0.2f;
        elevation[2 * width + 4] = 0.6f;
        elevation[width + 4] = 0.5f;
        var drainage = DrainageMap.Build(width, width, elevation);

        var bodies = WaterBodyMap.Build(width, width, elevation, 0.4f, drainage);

        Assert.True(bodies.Ocean[4]);
        Assert.False(bodies.Ocean[4 * width + 4]);
        var basin = Assert.Single(bodies.Lakes);
        Assert.Equal(9, basin.TileCount);
        Assert.Equal(0.6f, basin.SurfaceElevation);
        Assert.Equal(0.4f, basin.MaximumDepth, 5);
        Assert.Equal(2 * width + 4, Assert.Single(basin.Outlets));
        Assert.Equal(basin.Id, bodies.LakeIds[4 * width + 4]);
        Assert.Equal(0, bodies.LakeIds[4]);
    }

    [Fact]
    public void LakeContoursAreNotTruncatedByAnArbitraryTileBudget()
    {
        const int width = 32;
        var elevation = Enumerable.Repeat(0.8f, width * width).ToArray();
        for (int row = 2; row < width - 2; row++)
            for (int column = 2; column < width - 2; column++)
                elevation[row * width + column] = 0.4f;
        elevation[width + 16] = 0.6f;
        elevation[16] = 0.2f;
        var drainage = DrainageMap.Build(width, width, elevation);

        var bodies = WaterBodyMap.Build(width, width, elevation, 0.3f, drainage);

        var basin = Assert.Single(bodies.Lakes);
        Assert.Equal(28 * 28, basin.TileCount);
        Assert.Equal(basin.TileCount, bodies.LakeIds.Count(id => id == basin.Id));
        Assert.All(basin.Outlets, outlet => Assert.Equal(0.6f, drainage.SpillElevation[outlet]));
        Assert.DoesNotContain(width, basin.Outlets);
    }

    [Fact]
    public void FlatOceanHasNoFreshwaterBasins()
    {
        var elevation = Enumerable.Repeat(0.2f, 24 * 16).ToArray();
        var drainage = DrainageMap.Build(24, 16, elevation);

        var bodies = WaterBodyMap.Build(24, 16, elevation, 0.4f, drainage);

        Assert.All(bodies.Ocean, Assert.True);
        Assert.All(bodies.LakeIds, id => Assert.Equal(0, id));
        Assert.Empty(bodies.Lakes);
    }

    [Fact]
    public void EveryLakeReceiverEventuallyLeavesItsBasinThroughARecordedOutlet()
    {
        const int width = 24;
        const int height = 16;
        var random = new Random(412);
        var elevation = Enumerable.Range(0, width * height).Select(_ => random.NextSingle()).ToArray();
        var drainage = DrainageMap.Build(width, height, elevation);
        var bodies = WaterBodyMap.Build(width, height, elevation, 0.3f, drainage);

        Assert.NotEmpty(bodies.Lakes);
        for (int index = 0; index < elevation.Length; index++)
        {
            int id = bodies.LakeIds[index];
            if (id == 0) continue;
            int current = index;
            int steps = 0;
            while (current >= 0 && bodies.LakeIds[current] == id)
            {
                Assert.True(steps++ < elevation.Length);
                current = drainage.Receivers[current];
            }
            Assert.Contains(current, bodies.Lakes[id - 1].Outlets);
        }
    }

    [Fact]
    public void WaterBodyDiscoveryObservesCancellation()
    {
        var elevation = new float[16];
        var drainage = DrainageMap.Build(4, 4, elevation);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            WaterBodyMap.Build(4, 4, elevation, 0.4f, drainage, cancellation.Token));
    }
}