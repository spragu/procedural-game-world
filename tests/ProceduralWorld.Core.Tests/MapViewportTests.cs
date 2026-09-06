using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class MapViewportTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void LargeMapDetailUsesBoundedFullResolutionCrops(int zoom)
    {
        var frame = MapViewport.Create(4096, 4096, 1000, 700, 2139.5, 2139.5, zoom);

        Assert.Equal(1, frame.Region.Stride);
        Assert.Equal(zoom, frame.DisplayScale);
        Assert.Equal(1000 / zoom, frame.Region.Width);
        Assert.Equal(700 / zoom, frame.Region.Height);
        Assert.True(frame.Region.X <= 2139 && frame.Region.X + frame.Region.Width > 2139);
        Assert.True(frame.Region.Y <= 2139 && frame.Region.Y + frame.Region.Height > 2139);
        Assert.True(frame.ImageWidth <= frame.CanvasWidth);
        Assert.True(frame.ImageHeight <= frame.CanvasHeight);
        Assert.True(frame.Region.PixelWidth * frame.Region.PixelHeight * 4 <= 1000 * 700 * 4);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-2)]
    public void FitShowsTheWholeWorldWithinTheViewport(int zoom)
    {
        var frame = MapViewport.Create(4096, 2560, 350, 500, 500, 500, zoom);

        Assert.Equal(0, frame.Region.X);
        Assert.Equal(0, frame.Region.Y);
        Assert.Equal(4096, frame.Region.Width);
        Assert.Equal(2560, frame.Region.Height);
        Assert.True(frame.Region.PixelWidth <= 350);
        Assert.True(frame.Region.PixelHeight <= 500);
        Assert.True(frame.ImageWidth <= 350);
        Assert.True(frame.ImageHeight <= 500);
        Assert.False(frame.TryGetPixel(10, 0, out _, out _));
        Assert.True(frame.TryGetPixel(frame.OffsetX + 1, frame.OffsetY + 1, out _, out _));
    }

    [Fact]
    public void DraggingAndWorldEdgesUseTheSamePixelToTileScale()
    {
        var frame = MapViewport.Create(4096, 4096, 800, 600, 2000, 2000, 4);
        var moved = MapViewport.Pan(4096, 4096, frame, 80, -40);
        Assert.Equal(frame.Region.X - 20, moved.Region.X);
        Assert.Equal(frame.Region.Y + 10, moved.Region.Y);
        var firstCorner = MapViewport.Pan(4096, 4096, frame, 100000, 100000);
        var lastCorner = MapViewport.Pan(4096, 4096, frame, -100000, -100000);
        Assert.Equal(0, firstCorner.Region.X);
        Assert.Equal(0, firstCorner.Region.Y);
        Assert.Equal(4096, lastCorner.Region.X + lastCorner.Region.Width);
        Assert.Equal(4096, lastCorner.Region.Y + lastCorner.Region.Height);
    }

    [Fact]
    public void ZoomKeepsThePointUnderTheCursorWithinOneTile()
    {
        var previous = MapViewport.Create(4096, 4096, 1000, 700, 2048, 2048, -1);
        const double canvasX = 520;
        const double canvasY = 275;
        double previousX = previous.Region.X + (canvasX - previous.OffsetX) * previous.Region.Stride / previous.DisplayScale;
        double previousY = previous.Region.Y + (canvasY - previous.OffsetY) * previous.Region.Stride / previous.DisplayScale;
        var next = MapViewport.ZoomAt(4096, 4096, previous, canvasX, canvasY, 4);
        double nextX = next.Region.X + (canvasX - next.OffsetX) / next.DisplayScale;
        double nextY = next.Region.Y + (canvasY - next.OffsetY) / next.DisplayScale;
        Assert.InRange(Math.Abs(previousX - nextX), 0, 1);
        Assert.InRange(Math.Abs(previousY - nextY), 0, 1);
    }

    [Fact]
    public void FramePickingMatchesTheCroppedRendererAndRejectsLetterboxing()
    {
        var map = TraversalTests.Terrain(64, 48, (column, row) => column == 40 && row == 30 ? BiomeId.RuinCourt : BiomeId.Grassland);
        var frame = MapViewport.Create(map.Width, map.Height, 81, 61, 40.5, 30.5, 4);
        var options = new RenderOptions { Region = frame.Region };
        double canvasX = frame.OffsetX + (40 - frame.Region.X + 0.5) * frame.DisplayScale;
        double canvasY = frame.OffsetY + (30 - frame.Region.Y + 0.5) * frame.DisplayScale;

        Assert.True(frame.TryGetPixel(canvasX, canvasY, out int pixelX, out int pixelY));
        Assert.True(WorldRenderer.TryPick(map, options, pixelX, pixelY, out var position, out var tile));
        Assert.Equal(40, position.X);
        Assert.Equal(30, position.Y);
        Assert.Equal(BiomeId.RuinCourt, tile.Biome);
        Assert.False(frame.TryGetPixel(0, 0, out _, out _));
        Assert.False(frame.TryGetPixel(frame.OffsetX + frame.ImageWidth, canvasY, out _, out _));
        Assert.False(frame.TryGetPixel(double.NaN, canvasY, out _, out _));
    }

    [Fact]
    public void CanvasBudgetAndTinyViewportsRemainValid()
    {
        var large = MapViewport.Create(4096, 4096, 8000, 8000, 0, 0, 1);
        Assert.Equal(MapViewport.MaxCanvasEdge, large.CanvasWidth);
        Assert.Equal(MapViewport.MaxCanvasEdge, large.CanvasHeight);
        var tiny = MapViewport.Create(16, 16, 1, 1, 8, 8, 8);
        Assert.Equal(1, tiny.Region.Width);
        Assert.True(tiny.ImageWidth <= 1);
        Assert.True(tiny.TryGetPixel(0.5, 0.5, out _, out _));
    }

    [Fact]
    public void InvalidCameraInputsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MapViewport.Create(0, 16, 800, 600, 0, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapViewport.Create(16, 16, 0, 600, 0, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapViewport.Create(16, 16, 800, 600, double.NaN, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapViewport.Create(16, 16, 800, 600, 0, 0, 3));
    }
}