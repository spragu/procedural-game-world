namespace ProceduralWorld.Core.Rendering;

public sealed record ViewportFrame(
    RenderRegion Region,
    int CanvasWidth,
    int CanvasHeight,
    double DisplayScale,
    double OffsetX,
    double OffsetY,
    int Zoom)
{
    public double ImageWidth => Region.PixelWidth * DisplayScale;
    public double ImageHeight => Region.PixelHeight * DisplayScale;
    public double CenterX => Region.X + Region.Width * 0.5;
    public double CenterY => Region.Y + Region.Height * 0.5;

    public bool TryGetPixel(double canvasX, double canvasY, out int pixelX, out int pixelY)
    {
        pixelX = pixelY = 0;
        if (!double.IsFinite(canvasX) || !double.IsFinite(canvasY) ||
            canvasX < OffsetX || canvasY < OffsetY || canvasX >= OffsetX + ImageWidth || canvasY >= OffsetY + ImageHeight)
            return false;
        pixelX = (int)Math.Floor((canvasX - OffsetX) / DisplayScale);
        pixelY = (int)Math.Floor((canvasY - OffsetY) / DisplayScale);
        return (uint)pixelX < (uint)Region.PixelWidth && (uint)pixelY < (uint)Region.PixelHeight;
    }
}

public static class MapViewport
{
    public const int MaxCanvasEdge = 1400;

    public static ViewportFrame Create(int mapWidth, int mapHeight, int canvasWidth, int canvasHeight,
        double centerX, double centerY, int zoom)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(mapWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(mapHeight, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(canvasWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(canvasHeight, 1);
        if (!double.IsFinite(centerX)) throw new ArgumentOutOfRangeException(nameof(centerX));
        if (!double.IsFinite(centerY)) throw new ArgumentOutOfRangeException(nameof(centerY));
        if (zoom is not (-2 or -1 or 1 or 2 or 4 or 8)) throw new ArgumentOutOfRangeException(nameof(zoom));

        canvasWidth = Math.Min(canvasWidth, MaxCanvasEdge);
        canvasHeight = Math.Min(canvasHeight, MaxCanvasEdge);
        RenderRegion region;
        double scale;
        if (zoom < 0)
        {
            double detail = zoom == -2 ? 0.5 : 1;
            int stride = Math.Max(1, (int)Math.Ceiling(Math.Max(mapWidth / (canvasWidth * detail), mapHeight / (canvasHeight * detail))));
            region = new RenderRegion(0, 0, mapWidth, mapHeight, stride);
            scale = Math.Min(canvasWidth / (double)region.PixelWidth, canvasHeight / (double)region.PixelHeight);
        }
        else
        {
            int width = Math.Min(mapWidth, Math.Max(1, canvasWidth / zoom));
            int height = Math.Min(mapHeight, Math.Max(1, canvasHeight / zoom));
            int originX = (int)Math.Clamp(Math.Floor(Math.Clamp(centerX, 0, mapWidth) - width * 0.5), 0, mapWidth - width);
            int originY = (int)Math.Clamp(Math.Floor(Math.Clamp(centerY, 0, mapHeight) - height * 0.5), 0, mapHeight - height);
            region = new RenderRegion(originX, originY, width, height, 1);
            scale = Math.Min(zoom, Math.Min(canvasWidth / (double)width, canvasHeight / (double)height));
        }

        return new ViewportFrame(region, canvasWidth, canvasHeight, scale,
            (canvasWidth - region.PixelWidth * scale) * 0.5,
            (canvasHeight - region.PixelHeight * scale) * 0.5, zoom);
    }

    public static ViewportFrame Pan(int mapWidth, int mapHeight, ViewportFrame frame, double dragX, double dragY)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!double.IsFinite(dragX)) throw new ArgumentOutOfRangeException(nameof(dragX));
        if (!double.IsFinite(dragY)) throw new ArgumentOutOfRangeException(nameof(dragY));
        if (frame.Zoom < 0) return frame;
        double tileScale = frame.Region.Stride / frame.DisplayScale;
        return Create(mapWidth, mapHeight, frame.CanvasWidth, frame.CanvasHeight,
            frame.CenterX - dragX * tileScale, frame.CenterY - dragY * tileScale, frame.Zoom);
    }

    public static ViewportFrame ZoomAt(int mapWidth, int mapHeight, ViewportFrame frame,
        double canvasX, double canvasY, int zoom)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var next = Create(mapWidth, mapHeight, frame.CanvasWidth, frame.CanvasHeight, frame.CenterX, frame.CenterY, zoom);
        if (zoom < 0 || !frame.TryGetPixel(canvasX, canvasY, out _, out _)) return next;
        double tileX = frame.Region.X + (canvasX - frame.OffsetX) * frame.Region.Stride / frame.DisplayScale;
        double tileY = frame.Region.Y + (canvasY - frame.OffsetY) * frame.Region.Stride / frame.DisplayScale;
        double centerX = tileX - (canvasX - next.OffsetX) / next.DisplayScale + next.Region.Width * 0.5;
        double centerY = tileY - (canvasY - next.OffsetY) / next.DisplayScale + next.Region.Height * 0.5;
        return Create(mapWidth, mapHeight, frame.CanvasWidth, frame.CanvasHeight, centerX, centerY, zoom);
    }
}