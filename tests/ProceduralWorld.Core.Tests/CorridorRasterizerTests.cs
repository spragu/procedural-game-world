using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class CorridorRasterizerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(31)]
    public void MergedSpansExactlyMatchNaiveSquareExpansion(int radius)
    {
        var terrain = TraversalTests.Terrain(32, 24, (_, _) => BiomeId.Grassland);
        TilePosition[] centers = [new(0, 0), new(31, 23), new(8, 8), new(8, 8), new(9, 9), new(10, 9), new(22, 9), new(23, 9), new(16, 20)];
        var expected = new HashSet<int>();
        foreach (var center in centers)
            for (int offsetY = -radius; offsetY <= radius; offsetY++)
                for (int offsetX = -radius; offsetX <= radius; offsetX++)
                    if (terrain.InBounds(center.X + offsetX, center.Y + offsetY))
                        expected.Add(terrain.Index(center.X + offsetX, center.Y + offsetY));

        var actual = CorridorRasterizer.ExpandSquares(terrain, centers, radius, CancellationToken.None);

        Assert.True(expected.SetEquals(actual));
    }

    [Fact]
    public void EmptyCorridorStaysEmpty()
    {
        var terrain = TraversalTests.Terrain(16, 16, (_, _) => BiomeId.Grassland);
        Assert.Empty(CorridorRasterizer.ExpandSquares(terrain, [], 3, CancellationToken.None));
    }

    [Fact]
    public void RasterizationHonorsCancellation()
    {
        var terrain = TraversalTests.Terrain(16, 16, (_, _) => BiomeId.Grassland);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            CorridorRasterizer.ExpandSquares(terrain, [new(4, 4)], 3, cancellation.Token));
    }
}