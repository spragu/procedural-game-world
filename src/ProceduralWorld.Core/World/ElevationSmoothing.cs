namespace ProceduralWorld.Core.World;

internal static class ElevationSmoothing
{
    public static int RadiusFor(int width, int height)
    {
        float mapRelative = WorldGenerationScale.MapRelativeFactor(width, height);
        return Math.Max(1, (int)MathF.Round((MathF.Sqrt(1f + 8f * mapRelative * mapRelative) - 1f) / 2f));
    }

    public static void Apply(float[] elevation, float[] scratch, int width, int height, int radius,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius);
        if (elevation.Length != checked(width * height) || scratch.Length != elevation.Length || ReferenceEquals(elevation, scratch))
            throw new ArgumentException("Smoothing requires distinct, matching elevation and scratch buffers.");
        cancellationToken.ThrowIfCancellationRequested();
        radius = Math.Min(radius, Math.Max(1, Math.Min(width, height) - 1));
        int diameter = radius * 2 + 1;
        for (int row = 0; row < height; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int start = row * width;
            double sum = 0;
            for (int offset = -radius; offset <= radius; offset++)
                sum += elevation[start + Math.Clamp(offset, 0, width - 1)];
            for (int column = 0; column < width; column++)
            {
                scratch[start + column] = (float)(sum / diameter);
                sum += (double)elevation[start + Math.Min(width - 1, column + radius + 1)] -
                    elevation[start + Math.Max(0, column - radius)];
            }
        }

        var sums = new double[width];
        for (int offset = -radius; offset <= radius; offset++)
        {
            int start = Math.Clamp(offset, 0, height - 1) * width;
            for (int column = 0; column < width; column++) sums[column] += scratch[start + column];
        }
        for (int row = 0; row < height; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int start = row * width;
            int incoming = Math.Min(height - 1, row + radius + 1) * width;
            int outgoing = Math.Max(0, row - radius) * width;
            for (int column = 0; column < width; column++)
            {
                int index = start + column;
                elevation[index] += ((float)(sums[column] / diameter) - elevation[index]) * 0.55f;
                sums[column] += (double)scratch[incoming + column] - scratch[outgoing + column];
            }
        }
    }
}
