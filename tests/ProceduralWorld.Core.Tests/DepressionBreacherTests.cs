using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.Tests;

public sealed class DepressionBreacherTests
{
    [Fact]
    public void DeepBasinGetsALowerRealSpillInsteadOfATruncatedLake()
    {
        const int width = 32;
        var elevation = Enumerable.Repeat(0.8f, width * width).ToArray();
        for (int row = 4; row < 28; row++)
            for (int column = 4; column < 28; column++)
                elevation[row * width + column] = 0.4f;
        elevation[3 * width + 16] = 0.6f;
        elevation[2 * width + 16] = 0.5f;
        elevation[width + 16] = 0.3f;
        elevation[16] = 0.2f;
        var original = (float[])elevation.Clone();
        var drainage = DrainageMap.Build(width, width, elevation);
        var bodies = WaterBodyMap.Build(width, width, elevation, 0.3f, drainage);

        int breached = DepressionBreacher.Carve(width, width, elevation, 0.3f, drainage, bodies, default);
        var rebuilt = DrainageMap.Build(width, width, elevation);
        var lakes = WaterBodyMap.Build(width, width, elevation, 0.3f, rebuilt);

        Assert.Equal(1, breached);
        var basin = Assert.Single(lakes.Lakes);
        Assert.Equal(24 * 24, basin.TileCount);
        Assert.Equal(0.4f + DepressionBreacher.MaximumLakeDepth, basin.SurfaceElevation, 5);
        Assert.All(basin.Outlets, outlet => Assert.Equal(basin.SurfaceElevation, elevation[outlet], 5));
        for (int index = 0; index < elevation.Length; index++)
            Assert.True(elevation[index] <= original[index]);
        Assert.Equal(original[16], elevation[16]);
        Assert.True(elevation[3 * width + 16] < original[3 * width + 16]);
    }

    [Fact]
    public void SingleCellPitsDrainInsteadOfCreatingScatteredBlockedTiles()
    {
        const int width = 16;
        var elevation = Enumerable.Repeat(0.6f, width * width).ToArray();
        elevation[8 * width + 8] = 0.5f;
        elevation[8] = 0.2f;
        var drainage = DrainageMap.Build(width, width, elevation);
        var bodies = WaterBodyMap.Build(width, width, elevation, 0.3f, drainage);

        Assert.Equal(1, DepressionBreacher.Carve(width, width, elevation, 0.3f, drainage, bodies, default));
        var rebuilt = DrainageMap.Build(width, width, elevation);
        var water = WaterBodyMap.Build(width, width, elevation, 0.3f, rebuilt);

        Assert.Empty(water.Lakes);
        Assert.True(water.Ocean[8]);
        Assert.All(elevation.Where(value => value != 0.2f), value => Assert.True(value >= 0.5f));
    }

    [Fact]
    public void BreachingDoesNotConnectBelowSeaLevelBasinsToSaltWater()
    {
        const int width = 16;
        var elevation = Enumerable.Repeat(0.6f, width * width).ToArray();
        elevation[8 * width + 8] = 0.1f;
        elevation[8] = 0.2f;
        var drainage = DrainageMap.Build(width, width, elevation);
        var bodies = WaterBodyMap.Build(width, width, elevation, 0.3f, drainage);

        DepressionBreacher.Carve(width, width, elevation, 0.3f, drainage, bodies, default);
        var rebuilt = DrainageMap.Build(width, width, elevation);
        var water = WaterBodyMap.Build(width, width, elevation, 0.3f, rebuilt);

        Assert.False(water.Ocean[8 * width + 8]);
        Assert.True(Assert.Single(water.Lakes).SurfaceElevation > 0.3f);
    }
}