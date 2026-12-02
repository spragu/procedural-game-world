namespace ProceduralWorld.Core.World;

/// <summary>A position as fractions of the world width and height, measured from its upper-left corner.</summary>
public readonly record struct DangerPoint(float X, float Y);

/// <summary>A point or polyline with distance falloff measured as a fraction of the longer world axis.</summary>
public sealed record DangerSource
{
    public IReadOnlyList<DangerPoint> Points { get; init; } = [];
    /// <summary>Omit the falloff for one centered source to use the original radial field.</summary>
    public float? Falloff { get; init; }
    public float Strength { get; init; } = 1f;

    internal const int MaximumSources = 8;
    internal const int MaximumPoints = 16;
    internal bool IsCenteredRadial => Falloff is null && Strength == 1f && Points is [{ X: .5f, Y: .5f }];

    internal static void Validate(IReadOnlyList<DangerSource> sources)
    {
        if (sources.Count is < 1 or > MaximumSources)
            throw new ArgumentOutOfRangeException(nameof(sources), $"Specify 1 to {MaximumSources} danger sources.");
        foreach (var source in sources)
        {
            if (source is null || source.Points is null || source.Points.Count is < 1 or > MaximumPoints ||
                source.Points.Any(point => !UnitInterval(point.X) || !UnitInterval(point.Y)) ||
                !UnitInterval(source.Strength) || source.Strength == 0f ||
                (source.Falloff is not { } falloff ? sources.Count != 1 || !source.IsCenteredRadial :
                    !UnitInterval(falloff) || falloff == 0f))
                throw new ArgumentOutOfRangeException(nameof(sources), "Invalid danger source coordinates, strength or falloff.");
        }
    }

    internal float DistanceSquared(float u, float v, float relativeWidth, float relativeHeight)
    {
        var first = Points[0];
        float x = (first.X - u) * relativeWidth;
        float y = (first.Y - v) * relativeHeight;
        float best = x * x + y * y;
        for (int index = 1; index < Points.Count; index++)
        {
            var point = Points[index];
            float nextX = (point.X - u) * relativeWidth;
            float nextY = (point.Y - v) * relativeHeight;
            float dx = nextX - x;
            float dy = nextY - y;
            float lengthSquared = dx * dx + dy * dy;
            float fraction = lengthSquared == 0 ? 0 : Math.Clamp(-(x * dx + y * dy) / lengthSquared, 0f, 1f);
            float offsetX = x + fraction * dx;
            float offsetY = y + fraction * dy;
            best = MathF.Min(best, offsetX * offsetX + offsetY * offsetY);
            (x, y) = (nextX, nextY);
        }
        return best;
    }

    private static bool UnitInterval(float value) => float.IsFinite(value) && value is >= 0f and <= 1f;
}
