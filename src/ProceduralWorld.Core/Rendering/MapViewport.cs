namespace ProceduralWorld.Core.Rendering;

public sealed record ViewportFrame(
    RenderRegion Region,
    int CanvasWidth,
    int CanvasHeight,
    double DisplayScale,
    double OffsetX,
    double OffsetY,
    double Zoom)
{
    public double ImageWidth => Region.PixelWidth * DisplayScale;
    public double ImageHeight => Region.PixelHeight * DisplayScale;
    public double CenterX { get; init; } = Region.X + Region.Width * 0.5;
    public double CenterY { get; init; } = Region.Y + Region.Height * 0.5;
    public int MapWidth { get; init; }
    public int MapHeight { get; init; }

    public bool TryGetPixel(double canvasX, double canvasY, out int pixelX, out int pixelY)
    {
        pixelX = pixelY = 0;
        if (!double.IsFinite(canvasX) || !double.IsFinite(canvasY) ||
            canvasX < 0 || canvasY < 0 || canvasX >= CanvasWidth || canvasY >= CanvasHeight ||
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
    public const double MaxZoom = 16;

    public static ViewportFrame Create(int mapWidth, int mapHeight, int canvasWidth, int canvasHeight,
        double centerX, double centerY, double zoom)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(mapWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(mapHeight, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(canvasWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(canvasHeight, 1);
        if (!double.IsFinite(centerX)) throw new ArgumentOutOfRangeException(nameof(centerX));
        if (!double.IsFinite(centerY)) throw new ArgumentOutOfRangeException(nameof(centerY));
        if (!double.IsFinite(zoom) || (zoom <= 0 && zoom is not (-2 or -1)) || zoom > MaxZoom)
            throw new ArgumentOutOfRangeException(nameof(zoom));

        canvasWidth = Math.Min(canvasWidth, MaxCanvasEdge);
        canvasHeight = Math.Min(canvasHeight, MaxCanvasEdge);
        RenderRegion region;
        double scale;
        double offsetX;
        double offsetY;
        if (zoom < 0)
        {
            double detail = zoom == -2 ? 0.5 : 1;
            int stride = Math.Max(1, (int)Math.Ceiling(Math.Max(mapWidth / (canvasWidth * detail), mapHeight / (canvasHeight * detail))));
            region = new RenderRegion(0, 0, mapWidth, mapHeight, stride);
            scale = Math.Min(canvasWidth / (double)region.PixelWidth, canvasHeight / (double)region.PixelHeight);
            offsetX = (canvasWidth - region.PixelWidth * scale) * 0.5;
            offsetY = (canvasHeight - region.PixelHeight * scale) * 0.5;
            centerX = mapWidth * 0.5;
            centerY = mapHeight * 0.5;
        }
        else
        {
            double fitScale = Math.Min(canvasWidth / (double)mapWidth, canvasHeight / (double)mapHeight);
            zoom = Math.Clamp(zoom, Math.Min(fitScale, MaxZoom), MaxZoom);
            double visibleWidth = Math.Min(mapWidth, canvasWidth / zoom);
            double visibleHeight = Math.Min(mapHeight, canvasHeight / zoom);
            double left = Math.Clamp(centerX - visibleWidth * 0.5, 0, mapWidth - visibleWidth);
            double top = Math.Clamp(centerY - visibleHeight * 0.5, 0, mapHeight - visibleHeight);
            int originX = (int)Math.Floor(left);
            int originY = (int)Math.Floor(top);
            int width = Math.Min(mapWidth - originX, (int)Math.Ceiling(left + visibleWidth) - originX);
            int height = Math.Min(mapHeight - originY, (int)Math.Ceiling(top + visibleHeight) - originY);
            int stride = Math.Max(1, (int)Math.Ceiling(Math.Max(width, height) / (double)MaxCanvasEdge));
            region = new RenderRegion(originX, originY, width, height, stride);
            scale = zoom * stride;
            offsetX = (canvasWidth - visibleWidth * zoom) * 0.5 - (left - originX) * zoom;
            offsetY = (canvasHeight - visibleHeight * zoom) * 0.5 - (top - originY) * zoom;
            centerX = left + visibleWidth * 0.5;
            centerY = top + visibleHeight * 0.5;
        }

        return new ViewportFrame(region, canvasWidth, canvasHeight, scale, offsetX, offsetY, zoom)
        {
            CenterX = centerX,
            CenterY = centerY,
            MapWidth = mapWidth,
            MapHeight = mapHeight
        };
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
        double canvasX, double canvasY, double zoom)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var next = Create(mapWidth, mapHeight, frame.CanvasWidth, frame.CanvasHeight, frame.CenterX, frame.CenterY, zoom);
        if (zoom < 0 || !frame.TryGetPixel(canvasX, canvasY, out _, out _)) return next;
        double tileX = frame.Region.X + (canvasX - frame.OffsetX) * frame.Region.Stride / frame.DisplayScale;
        double tileY = frame.Region.Y + (canvasY - frame.OffsetY) * frame.Region.Stride / frame.DisplayScale;
        double centerX = next.CenterX + tileX - next.Region.X - (canvasX - next.OffsetX) * next.Region.Stride / next.DisplayScale;
        double centerY = next.CenterY + tileY - next.Region.Y - (canvasY - next.OffsetY) * next.Region.Stride / next.DisplayScale;
        return Create(mapWidth, mapHeight, frame.CanvasWidth, frame.CanvasHeight, centerX, centerY, zoom);
    }
}