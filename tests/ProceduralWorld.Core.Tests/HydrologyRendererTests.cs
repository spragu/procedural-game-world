using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class HydrologyRendererTests
{
    [Fact]
    public void WaterFeaturesRemainDistinctWithoutGameplayMetadata()
    {
        var map = Fixture();
        var options = new RenderOptions { View = MapView.Hydrology };
        var pixels = WorldRenderer.RenderRgba(map, options);

        Assert.False(WorldRenderer.RequiresGameplay(MapView.Hydrology));
        Assert.Equal(new byte[] { 108, 212, 169, 255 }, Pixel(2, 2));
        Assert.Equal(new byte[] { 65, 176, 223, 255 }, Pixel(3, 3));
        Assert.Equal(new byte[] { 65, 176, 223, 255 }, Pixel(6, 2));
        Assert.Equal(new byte[] { 109, 148, 215, 255 }, Pixel(10, 2));
        Assert.Equal(new byte[] { 24, 48, 65, 255 }, Pixel(2, 10));
        Assert.NotEqual(Pixel(2, 10), Pixel(0, 0));

        byte[] Pixel(int column, int row) => pixels.AsSpan((row * map.Width + column) * 4, 4).ToArray();
    }

    [Theory]
    [InlineData(0, 3, 3, BiomeId.River)]
    [InlineData(4, 6, 2, BiomeId.AncientRoad)]
    [InlineData(8, 10, 2, BiomeId.Lake)]
    public void CroppedOverviewPickingMatchesTheStrongestDrawnWaterFeature(int originX, int expectedX, int expectedY, BiomeId expected)
    {
        var map = Fixture();
        var options = new RenderOptions { View = MapView.Hydrology, Region = new RenderRegion(originX, 0, 4, 4, 4) };

        var pixels = WorldRenderer.RenderRgba(map, options);

        Assert.True(WorldRenderer.TryPick(map, options, 0, 0, out var position, out var tile));
        Assert.Equal(new TilePosition(expectedX, expectedY), position);
        Assert.Equal(expected, tile.Biome);
        var color = WorldRenderer.HydrologyColor(tile, map.Options.SeaLevel);
        Assert.Equal(new byte[] { color.R, color.G, color.B, 255 }, pixels);
        Assert.False(WorldRenderer.TryPick(map, options, 1, 0, out _, out _));
    }

    private static WorldMap Fixture()
    {
        var tiles = Enumerable.Repeat(new WorldTile(BiomeId.Grassland, 0.6f, 0.5f, 0.5f, 20f, 0f, 0f, 0f), 32 * 16).ToArray();
        tiles[2 * 32 + 2] = new WorldTile(BiomeId.Stream, 0.6f, 0.5f, 0.6f, 20f, 0.25f, 0f, 0f);
        tiles[3 * 32 + 3] = new WorldTile(BiomeId.River, 0.6f, 0.5f, 0.8f, 20f, 0.9f, 0f, 0f);
        tiles[2 * 32 + 6] = new WorldTile(BiomeId.AncientRoad, 0.6f, 0.5f, 0.8f, 20f, 0.75f, 0f, 0f);
        tiles[2 * 32 + 10] = new WorldTile(BiomeId.Lake, 0.2f, 0.5f, 0.8f, 20f, 0f, 0f, 0f);
        tiles[10 * 32 + 2] = new WorldTile(BiomeId.Ocean, 0.2f, 0.5f, 0.8f, 0f, 0f, 0f, 0f);
        return new WorldMap(new WorldGenerationOptions { Width = 32, Height = 16 }, tiles);
    }
}