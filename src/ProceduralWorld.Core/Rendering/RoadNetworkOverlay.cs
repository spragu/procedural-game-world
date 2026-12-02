using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Rendering;

internal static class RoadNetworkOverlay
{
    public static byte[] Build(GameplayWorld world, RenderRegion region, int selectedRoadId)
    {
        var overlay = new byte[region.PixelWidth * region.PixelHeight];
        if (world.RoadNetwork is { } network)
        {
            foreach (var road in network.Roads.OrderBy(road => road.Kind == RoadKind.RegionalLoop ? 1 : 0))
                PaintRoad(road.Route, (byte)((int)road.Kind + 1), road.Width);
            if (network.Roads.FirstOrDefault(road => road.Id == selectedRoadId) is { } selected)
                PaintRoad(selected.Route, 4, selected.Width);
            foreach (var node in network.Nodes)
                Paint(node.Position, 2, node.Kind switch
                {
                    RoadNodeKind.Landing => 5,
                    RoadNodeKind.RegionalJunction => 6,
                    _ => 7,
                });
        }
        else
        {
            foreach (var route in world.Routes) PaintRoad(route, 3);
            Paint(world.Entry, 2, 5);
            Paint(world.Landmark.Center, 2, 7);
        }
        return overlay;

        void PaintRoad(WorldRoute route, byte kind, float? width = null)
        {
            int roadRadius = Math.Max(0, (int)((width ?? world.Profile.MinimumRouteWidth) /
                (world.Traversal.Scale.TileSize * region.Stride * 2f)));
            foreach (var position in route.Tiles) Paint(position, roadRadius, kind);
        }

        void Paint(TilePosition position, int radius, byte kind)
        {
            int column = (int)Math.Floor((position.X - region.X) / (double)region.Stride);
            int row = (int)Math.Floor((position.Y - region.Y) / (double)region.Stride);
            for (int pixelY = Math.Max(0, row - radius); pixelY <= Math.Min(region.PixelHeight - 1, row + radius); pixelY++)
                for (int pixelX = Math.Max(0, column - radius); pixelX <= Math.Min(region.PixelWidth - 1, column + radius); pixelX++)
                    if ((pixelX - column) * (pixelX - column) + (pixelY - row) * (pixelY - row) <= radius * radius)
                        overlay[pixelY * region.PixelWidth + pixelX] = kind;
        }
    }

    public static Rgb Color(byte kind) => kind switch
    {
        1 => WorldRenderer.RoadColor(RoadKind.CoastalApproach),
        2 => WorldRenderer.RoadColor(RoadKind.RegionalLoop),
        3 => WorldRenderer.RoadColor(RoadKind.InwardApproach),
        4 => new(250, 249, 235),
        5 => new(44, 241, 177),
        6 => new(243, 218, 144),
        _ => new(239, 148, 134),
    };
}
