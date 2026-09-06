namespace ProceduralWorld.Core.World.Gameplay;

internal static class CorridorRasterizer
{
    public static HashSet<int> ExpandSquares(
        WorldMap terrain, IEnumerable<TilePosition> centers, int radius, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        cancellationToken.ThrowIfCancellationRequested();
        var rows = new List<(int From, int To)>?[terrain.Height];
        foreach (var center in centers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int from = Math.Max(0, center.X - radius);
            int to = Math.Min(terrain.Width - 1, center.X + radius);
            if (from > to) continue;
            for (int row = Math.Max(0, center.Y - radius); row <= Math.Min(terrain.Height - 1, center.Y + radius); row++)
            {
                rows[row] ??= [];
                rows[row]!.Add((from, to));
            }
        }

        var result = new HashSet<int>();
        for (int row = 0; row < rows.Length; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var spans = rows[row];
            if (spans is null) continue;
            spans.Sort(static (left, right) => left.From.CompareTo(right.From));
            int from = spans[0].From;
            int to = spans[0].To;
            for (int span = 1; span < spans.Count; span++)
            {
                if (spans[span].From <= to + 1)
                {
                    to = Math.Max(to, spans[span].To);
                    continue;
                }
                AddSpan();
                from = spans[span].From;
                to = spans[span].To;
            }
            AddSpan();

            void AddSpan()
            {
                int offset = row * terrain.Width;
                for (int column = from; column <= to; column++) result.Add(offset + column);
            }
        }
        return result;
    }
}