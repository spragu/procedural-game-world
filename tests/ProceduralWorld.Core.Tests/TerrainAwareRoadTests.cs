using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class TerrainAwareRoadTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoutesAvoidCostlyGroundWhenAFlatDetourIsAvailable(bool steep)
    {
        var map = TraversalTests.Terrain(48, 24, (_, _) => BiomeId.Grassland);
        var tiles = map.Tiles.ToArray();
        for (int y = 9; y <= 15; y++)
            for (int x = 14; x <= 27; x++)
            {
                int index = map.Index(x, y);
                tiles[index] = steep
                    ? new WorldTile(BiomeId.Grassland, (x & 1) == 0 ? .4f : .7f, .5f, .5f, x, 0, 0, 0)
                    : tiles[index].WithBiome(BiomeId.Marsh);
            }
        map = new WorldMap(map.Options, tiles);
        var profile = TraversalTests.SmallProfile with { WorldExtent = 48 };
        var start = new TilePosition(6, 12);
        var end = new TilePosition(34, 12);
        bool Costly(TilePosition tile) => tile.X is >= 14 and <= 27 && tile.Y is >= 9 and <= 15;
        var legacy = RoutePlanner.Find(TraversalPlanner.Build(map, profile), start, end, .5f)!;
        var traversal = TraversalPlanner.Build(map, profile with { TerrainAwareRoads = true });
        var revised = RoutePlanner.Find(traversal, start, end, .5f)!;
        Assert.Contains(legacy.Tiles, Costly);
        Assert.DoesNotContain(revised.Tiles, Costly);
        Assert.All(revised.Tiles.Zip(revised.Tiles.Skip(1)), pair => Assert.True(traversal.CanStep(pair.First, pair.Second)));
    }

    [Fact]
    public void SmoothingRasterizesAValidStraightLineAtAnArbitraryAngle()
    {
        var map = TraversalTests.Terrain(48, 24, (_, _) => BiomeId.Grassland);
        var traversal = TraversalPlanner.Build(map, TraversalTests.SmallProfile with { WorldExtent = 48, TerrainAwareRoads = true });
        var start = new TilePosition(6, 5);
        var end = new TilePosition(25, 12);
        var route = RoutePlanner.Find(traversal, start, end, .5f)!;
        Assert.Equal(start, route.Tiles[0]);
        Assert.Equal(end, route.Tiles[^1]);
        Assert.All(route.Tiles, tile => Assert.True(Math.Abs(tile.Y - (5 + (tile.X - 6) * 7 / 19.0)) <= .51));
    }
}
