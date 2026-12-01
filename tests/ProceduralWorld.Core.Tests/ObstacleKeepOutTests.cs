using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.Tests;

public sealed class ObstacleKeepOutTests
{
    [Theory]
    [InlineData(8, 2f)]
    [InlineData(16, 1f)]
    [InlineData(32, 0.5f)]
    public void NoFootprintCanEnterTheMarginInWorldUnits(int width, float tileSize)
    {
        var terrain = TraversalTests.Terrain(width, width / 2, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile);
        Assert.Equal(tileSize, traversal.Scale.TileSize);
        var reservations = new GameplayReservation[terrain.TileCount];
        int centerX = terrain.Width / 2;
        int centerY = terrain.Height / 2;
        reservations[terrain.Index(centerX, centerY)] = GameplayReservation.NetworkRoad | GameplayReservation.NoSpawn;
        var field = ObstacleKeepOutField.Build(traversal, reservations);

        const float footprintRadius = 0.5f;
        bool anyPlaceable = false;
        for (int y = 0; y < terrain.Height; y++)
            for (int x = 0; x < terrain.Width; x++)
            {
                float dx = Math.Max(0f, (Math.Abs(x - centerX) - 0.5f) * tileSize);
                float dy = Math.Max(0f, (Math.Abs(y - centerY) - 0.5f) * tileSize);
                float distance = MathF.Sqrt(dx * dx + dy * dy);
                if (distance < ObstacleKeepOutField.Margin + footprintRadius)
                    Assert.False(field.Allows(x, y, footprintRadius));
                anyPlaceable |= field.Allows(x, y, footprintRadius);
            }
        Assert.True(anyPlaceable);
    }

    [Fact]
    public void EveryReservationFlagContributesToTheField()
    {
        var terrain = TraversalTests.Terrain(16, 16, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(terrain, TraversalTests.SmallProfile);
        var reservations = new GameplayReservation[terrain.TileCount];
        var flags = Enum.GetValues<GameplayReservation>().Where(flag => flag != GameplayReservation.None).ToArray();
        for (int index = 0; index < flags.Length; index++) reservations[terrain.Index(index, 6)] = flags[index];

        var field = ObstacleKeepOutField.Build(traversal, reservations);
        for (int index = 0; index < flags.Length; index++)
        {
            Assert.Equal(0f, field.DistanceAt(index, 6));
            Assert.Equal(0.5f, field.DistanceAt(index, 7));
        }

        var empty = ObstacleKeepOutField.Build(traversal, new GameplayReservation[terrain.TileCount]);
        Assert.Equal(float.PositiveInfinity, empty.DistanceAt(0, 0));
    }
}
