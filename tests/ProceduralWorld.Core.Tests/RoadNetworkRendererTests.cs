using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class RoadNetworkRendererTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    public void RoadViewShowsAllRoadKindsAndEveryLandingAtOverviewScales(int stride)
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() }).Gameplay!;
        var options = new RenderOptions { View = MapView.Roads, Gameplay = world, Region = new RenderRegion(0, 0, 512, 320, stride) };

        var pixels = WorldRenderer.RenderRgba(world.Terrain, options);

        Assert.Equal(WorldRenderer.BufferSize(world.Terrain, options), pixels.Length);
        foreach (RoadKind kind in Enum.GetValues<RoadKind>())
        {
            var color = WorldRenderer.RoadColor(kind);
            Assert.Contains(Enumerable.Range(0, pixels.Length / 4), index => pixels[index * 4] == color.R &&
                pixels[index * 4 + 1] == color.G && pixels[index * 4 + 2] == color.B);
        }
        int pixelWidth = options.Region.Value.PixelWidth;
        foreach (var landing in world.Landings)
        {
            int pixel = ((landing.Center.Y / stride) * pixelWidth + landing.Center.X / stride) * 4;
            Assert.Equal(new byte[] { 44, 241, 177, 255 }, pixels.AsSpan(pixel, 4).ToArray());
        }
    }

    [Fact]
    public void RoadSelectionAndCroppedRenderingRemainBounded()
    {
        var world = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() }).Gameplay!;
        var road = world.RoadNetwork!.Roads.First(road => road.Kind == RoadKind.RegionalLoop);
        var midpoint = road.Route.Tiles[road.Route.Tiles.Count / 2];
        var options = new RenderOptions
        {
            View = MapView.Roads, Gameplay = world, SelectedRoadId = road.Id,
            Region = new RenderRegion(Math.Max(0, midpoint.X - 16), Math.Max(0, midpoint.Y - 16), 32, 32, 1),
        };

        var pixels = WorldRenderer.RenderRgba(world.Terrain, options);

        Assert.Equal(32 * 32 * 4, pixels.Length);
        Assert.Contains(Enumerable.Range(0, pixels.Length / 4), index => pixels[index * 4] == 250 && pixels[index * 4 + 1] == 249 && pixels[index * 4 + 2] == 235);
        Assert.True(WorldRenderer.TryPick(world.Terrain, options, 16, 16, out var position, out _));
        Assert.Equal(midpoint, position);
        Assert.True(WorldRenderer.RequiresGameplay(MapView.Roads));
    }
}