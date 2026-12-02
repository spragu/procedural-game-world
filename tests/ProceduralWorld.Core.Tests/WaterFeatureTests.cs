using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.Tests;

public sealed class WaterFeatureTests
{
    [Fact]
    public void AStreamCrossingKeepsItsWalkableWaterAndReservesTheFord()
    {
        var map = TraversalTests.Terrain(32, 16, (x, _) => x == 10 ? BiomeId.Stream : BiomeId.Grassland);
        var route = new WorldRoute("Ford route", [new(9, 7), new(10, 8), new(11, 9)], 6, 1);
        var crossings = new List<WorldCrossing>();
        var reservations = new GameplayReservation[map.TileCount];
        CrossingPlanner.AddFords(map, [route, route], 6, crossings, reservations, CancellationToken.None);
        var ford = Assert.Single(crossings);
        Assert.True(ford.IsFord);
        Assert.Equal(new(10, 8), ford.Center);
        Assert.Equal(BiomeId.Stream, map[10, 8].Biome);
        Assert.Equal(GameplayReservation.Crossing | GameplayReservation.NoSpawn, reservations[map.Index(10, 8)]);
        Assert.Equal(0, ford.DistanceTo(new(10, 8), map.Scale.TileSize));
    }

    [Fact]
    public void ADescendingChannelWithCliffBanksGetsAnOrientedWaterfall()
    {
        var baseMap = TraversalTests.Terrain(32, 16, (_, _) => BiomeId.Grassland);
        var tiles = baseMap.Tiles.ToArray();
        tiles[baseMap.Index(10, 7)] = new(BiomeId.RockyMountain, .85f, .5f, .5f, 1, 0, 0, .5f);
        tiles[baseMap.Index(10, 8)] = new(BiomeId.Stream, .8f, .5f, .5f, 1, .6f, 0, .5f);
        tiles[baseMap.Index(11, 8)] = new(BiomeId.Stream, .65f, .5f, .5f, 1, .8f, 0, .5f);
        var map = new WorldMap(baseMap.Options with { Terraces = new CliffTerraces() }, tiles);
        var waterfall = Assert.Single(WaterfallPlanner.Find(map, CancellationToken.None));
        Assert.Equal(new(10, 8), waterfall.Crest);
        Assert.Equal(new(11, 8), waterfall.Pool);
        Assert.InRange(waterfall.Drop, 5.99f, 6.01f);
    }
}
