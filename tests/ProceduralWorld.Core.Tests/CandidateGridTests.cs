using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class CandidateGridTests
{
    [Theory]
    [InlineData(4096, 4096, 4096)]
    [InlineData(4096, 4096, 8192)]
    [InlineData(1024, 640, 4096)]
    [InlineData(512, 320, 8192)]
    public void CandidatesCoverBothAxesInsteadOfAliasingToColumns(int width, int height, int budget)
    {
        var candidates = CandidateGrid.Indices(width, height, budget, CancellationToken.None).ToArray();
        var columns = candidates.Select(index => index % width).Distinct().ToArray();
        var rows = candidates.Select(index => index / width).Distinct().ToArray();
        Assert.True(columns.Length >= 32);
        Assert.True(rows.Length >= 32);
        Assert.True(columns.Min() < width / 16);
        Assert.True(columns.Max() > width * 15 / 16);
        Assert.True(rows.Min() < height / 16);
        Assert.True(rows.Max() > height * 15 / 16);
        Assert.Equal(candidates.Length, candidates.Distinct().Count());
        Assert.All(candidates, index => Assert.InRange(index, 0, width * height - 1));
    }
}