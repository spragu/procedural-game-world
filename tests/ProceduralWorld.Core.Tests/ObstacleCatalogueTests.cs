using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Tests;

public sealed class ObstacleCatalogueTests
{
    [Fact]
    public void LoadsTheBuiltInOakWithItsStableId()
    {
        var oak = ObstacleCatalogue.BuiltIn["oak"];

        Assert.Equal("oak", oak.Id);
        Assert.Equal(new ObstacleFootprint(ObstacleFootprintShape.Circle, 1.2f, 1.2f), oak.Footprint);
        Assert.Equal(ObstacleCollision.Solid, oak.Collision);
        Assert.Equal(ObstacleHeight.Tall, oak.Height);
        Assert.Collection(oak.Tags, tag => Assert.Equal("vegetation", tag), tag => Assert.Equal("tree", tag));
        Assert.Equal(4, oak.Variants);
        Assert.Equal(ObstacleRotation.Free, oak.Rotation);
    }

    [Theory]
    [InlineData("footprint: { shape: circle, radius: -1 }", "'radius' must be positive.")]
    [InlineData("footprint: { shape: circle, radius: 0.6, width: 2 }", "A footprint needs")]
    [InlineData("footprint: {", "Invalid catalogue file")]
    public void RejectsInvalidCatalogueFilesByName(string footprint, string reason)
    {
        string name = $"bad-oak-{Guid.NewGuid():N}.yaml";
        string path = Path.Combine(Path.GetTempPath(), name);
        try
        {
            File.WriteAllText(path, footprint + "\ncollision: solid\nheight: tall\ntags: [tree]\nvariants: 4\nrotation: free\n");
            var exception = Assert.Throws<InvalidDataException>(() => ObstacleCatalogue.LoadFile(path));
            Assert.Contains(name, exception.Message);
            Assert.Contains(reason, exception.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
