using ProceduralWorld.Core.Archive;

namespace ProceduralWorld.Core.World.Gameplay;

internal static class TerrainParcelPlanner
{
    private const GameplayReservation Roads = GameplayReservation.PrimaryRoute | GameplayReservation.AlternateRoute |
        GameplayReservation.NetworkRoad | GameplayReservation.Crossing;

    public static WorldParcelPlan Build(GameplayWorld world, int target, int minimum, CancellationToken token)
    {
        var map = world.Terrain;
        int width = map.Width, height = map.Height;
        if (width is < 8 or > 2048 || height is < 8 or > 2048 ||
            target is < 64 or > 16384 || minimum < 64 || minimum > target || map.TileCount < minimum)
            throw new InvalidDataException("Parcel areas and raster must fit the registry limits.");

        int spacing = (int)Math.Sqrt(target);
        if ((long)((width + spacing - 1) / spacing) * ((height + spacing - 1) / spacing) > WorldParcelPlan.MaximumPlots)
            throw new InvalidDataException("Increase the target parcel area to fit the registry's parcel limit.");

        var feature = new byte[map.TileCount];
        for (int tile = 0; tile < feature.Length; tile++)
        {
            if (Biomes.Get(map.Tiles[tile].Biome).IsWater) feature[tile] |= 1;
            if ((world.Reservations[tile] & Roads) != 0) feature[tile] |= 2;
        }
        var assignments = new int[map.TileCount];
        Array.Fill(assignments, -1);
        var distance = new int[map.TileCount];
        Array.Fill(distance, int.MaxValue);
        var queue = new PriorityQueue<(int Tile, int Plot), (int Distance, int Tile)>();
        var area = new List<int>();
        for (int top = 0; top < height; top += spacing)
            for (int left = 0; left < width; left += spacing)
            {
                int right = Math.Min(left + spacing, width), bottom = Math.Min(top + spacing, height);
                int centerX = (left + right - 1) / 2, centerY = (top + bottom - 1) / 2;
                int best = int.MaxValue, seed = -1;
                for (int y = top; y < bottom; y++)
                    for (int x = left; x < right; x++)
                    {
                        int tile = map.Index(x, y);
                        int cost = (x - centerX) * (x - centerX) + (y - centerY) * (y - centerY);
                        if (feature[tile] != 0 || !world.Traversal.CanOccupy(x, y)) cost += spacing * spacing;
                        if (cost < best) { best = cost; seed = tile; }
                    }
                Enqueue(seed, area.Count, 0);
                area.Add(0);
            }
        Grow(countArea: true);

        var compact = new int[area.Count];
        int plots = 0;
        int largest = area.IndexOf(area.Max());
        for (int id = 0; id < area.Count; id++)
            compact[id] = area[id] >= minimum || id == largest ? plots++ : -1;
        for (int tile = 0; tile < assignments.Length; tile++)
        {
            assignments[tile] = compact[assignments[tile]];
            distance[tile] = int.MaxValue;
        }
        for (int tile = 0; tile < assignments.Length; tile++)
            if (assignments[tile] >= 0)
                Expand(tile, assignments[tile], 0);
        Grow(countArea: false);
        return WorldParcelPlan.Encode(assignments, target, minimum, plots);

        void Enqueue(int tile, int plot, int cost)
        {
            if (cost >= distance[tile]) return;
            distance[tile] = cost;
            queue.Enqueue((tile, plot), (cost, tile));
        }

        void Expand(int cell, int plot, int cost)
        {
            for (int direction = 0; direction < 4; direction++)
            {
                int next = WorldParcelPlan.Neighbor(cell, direction, width, height);
                if (next < 0 || assignments[next] >= 0) continue;
                int transition = feature[cell] ^ feature[next];
                int boundary = ((transition & 1) != 0 ? 28 : 0) + ((transition & 2) != 0 ? 16 : 0) +
                    (world.Regions.Labels[cell] != world.Regions.Labels[next] ? 20 : 0);
                Enqueue(next, plot, cost + 1 + boundary);
            }
        }

        void Grow(bool countArea)
        {
            int visited = 0;
            while (queue.TryDequeue(out var current, out var priority))
            {
                if (assignments[current.Tile] >= 0 || priority.Distance != distance[current.Tile]) continue;
                if ((visited++ & 1023) == 0) token.ThrowIfCancellationRequested();
                assignments[current.Tile] = current.Plot;
                if (countArea) area[current.Plot]++;
                Expand(current.Tile, current.Plot, priority.Distance);
            }
        }
    }
}
