namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal static class StructureConnectivity
{
    internal static bool PreservesLocalAccess(TraversalMap traversal, IReadOnlyList<int> footprint,
        ReadOnlyMemory<WorldTileCollision> placed, CancellationToken cancellationToken)
    {
        var map = traversal.Terrain;
        float tileSize = traversal.Scale.TileSize;
        float playerRadius = traversal.Profile.PlayerRadius;
        int margin = (int)MathF.Ceiling(Math.Max(1f, playerRadius) / tileSize + 0.5f);
        int left = Math.Max(0, footprint.Min(index => index % map.Width) - margin);
        int right = Math.Min(map.Width - 1, footprint.Max(index => index % map.Width) + margin);
        int top = Math.Max(0, footprint.Min(index => index / map.Width) - margin);
        int bottom = Math.Min(map.Height - 1, footprint.Max(index => index / map.Width) + margin);
        int width = right - left + 1;
        int height = bottom - top + 1;
        var newBlockers = footprint.ToHashSet();
        var tiles = new byte[width * height];
        var frontier = new Queue<int>();
        const byte BeforeOpen = 1, AfterOpen = 2, BeforeReached = 4, AfterReached = 8;

        ReadOnlySpan<float> radii = [playerRadius, 0.35f, 1f];
        foreach (float radius in radii)
        {
            Array.Clear(tiles);
            int reach = (int)MathF.Ceiling(radius / tileSize + 0.5f) - 1;
            for (int y = 0; y < height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int x = 0; x < width; x++)
                {
                    int worldX = left + x;
                    int worldY = top + y;
                    if (!traversal.CanOccupy(worldX, worldY, radius)) continue;
                    bool beforeOpen = true;
                    bool afterOpen = true;
                    for (int dy = -reach; dy <= reach && beforeOpen; dy++)
                        for (int dx = -reach; dx <= reach; dx++)
                        {
                            if (!map.InBounds(worldX + dx, worldY + dy))
                            {
                                beforeOpen = false;
                                break;
                            }
                            int index = map.Index(worldX + dx, worldY + dy);
                            if ((placed.Span[index] & WorldTileCollision.BlocksWalking) != 0)
                            {
                                beforeOpen = false;
                                break;
                            }
                            if (newBlockers.Contains(index)) afterOpen = false;
                        }
                    if (beforeOpen) tiles[y * width + x] = afterOpen ? (byte)(BeforeOpen | AfterOpen) : BeforeOpen;
                }
            }

            Flood(BeforeOpen, BeforeReached);
            Flood(AfterOpen, AfterReached);
            foreach (byte tile in tiles)
                if ((tile & (BeforeReached | AfterOpen | AfterReached)) == (BeforeReached | AfterOpen)) return false;
        }
        return true;

        void Flood(byte open, byte reached)
        {
            for (int x = 0; x < width; x++)
            {
                Visit(x, 0);
                Visit(x, height - 1);
            }
            for (int y = 1; y < height - 1; y++)
            {
                Visit(0, y);
                Visit(width - 1, y);
            }
            while (frontier.TryDequeue(out int index))
            {
                int x = index % width;
                int y = index / width;
                Visit(x - 1, y);
                Visit(x + 1, y);
                Visit(x, y - 1);
                Visit(x, y + 1);
            }

            void Visit(int x, int y)
            {
                if ((uint)x >= (uint)width || (uint)y >= (uint)height) return;
                int index = y * width + x;
                if ((tiles[index] & (open | reached)) != open) return;
                tiles[index] |= reached;
                frontier.Enqueue(index);
            }
        }
    }
}
