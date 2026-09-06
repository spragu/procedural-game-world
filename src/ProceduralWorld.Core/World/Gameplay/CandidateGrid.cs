namespace ProceduralWorld.Core.World.Gameplay;

internal static class CandidateGrid
{
    public static IEnumerable<int> Indices(int width, int height, int budget, CancellationToken cancellationToken)
    {
        int step = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt((float)width * height / budget)));
        for (int row = step / 2; row < height; row += step)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int column = step / 2; column < width; column += step)
                yield return row * width + column;
        }
    }
}