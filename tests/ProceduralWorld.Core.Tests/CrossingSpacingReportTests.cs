using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class CrossingSpacingReportTests
{
    [Theory]
    [InlineData(BiomeId.RiverBridge)]
    [InlineData(BiomeId.Stream)]
    public void MeasuresAlongTheBankAndCountsAnUnconnectedReach(BiomeId crossing)
    {
        var terrain = TraversalTests.Terrain(16, 16, (x, y) => (x, y) switch
        {
            (2, 8) => crossing,
            (>= 3 and <= 6, 8) or (12, 8) => BiomeId.River,
            _ => BiomeId.Grassland,
        });

        var report = CrossingSpacingReport.Measure(terrain, 0.5f);

        Assert.Equal(5, report.RiverTiles);
        Assert.Equal(1, report.RiverTilesWithoutCrossing);
        Assert.Equal(0.2f, report.ShareWithoutCrossing);
        Assert.Equal(1.5f, report.MedianDistance);
        Assert.Equal(2f, report.NinetiethPercentileDistance);
        Assert.Equal(2f, report.LongestDistance);
    }

    [Fact]
    public void AStreamAwayFromTheBanksDoesNotCountAsACrossing()
    {
        var terrain = TraversalTests.Terrain(16, 16, (x, _) => x switch
        {
            4 => BiomeId.River,
            8 => BiomeId.Stream,
            _ => BiomeId.Grassland,
        });

        var report = CrossingSpacingReport.Measure(terrain, 2f);

        Assert.Equal(1f, report.ShareWithoutCrossing);
        Assert.Null(report.MedianDistance);
        Assert.Null(report.NinetiethPercentileDistance);
        Assert.Null(report.LongestDistance);
    }
}
