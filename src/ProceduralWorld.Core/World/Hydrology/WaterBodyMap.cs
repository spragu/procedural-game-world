namespace ProceduralWorld.Core.World.Hydrology;

internal sealed record LakeBasin(int Id, int Seed, int TileCount, float SurfaceElevation,
    float MaximumDepth, IReadOnlyList<int> Outlets);

internal sealed record WaterBodyMap(bool[] Ocean, int[] LakeIds, IReadOnlyList<LakeBasin> Lakes)
{
    public static WaterBodyMap Build(int width, int height, float[] elevation, float seaLevel,
        DrainageMap drainage, CancellationToken cancellationToken = default) =>
        Build(width, height, elevation, seaLevel, drainage, null, cancellationToken);

    public static WaterBodyMap Build(int width, int height, float[] elevation, float seaLevel,
        DrainageMap drainage, bool[]? oceanMask, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ocean = oceanMask ?? OceanMask.Build(width, height, elevation, seaLevel, cancellationToken);
        var lakeIds = new int[elevation.Length];
        var lakes = new List<LakeBasin>();
        var frontier = new Queue<int>();

        for (int seed = 0; seed < elevation.Length; seed++)
        {
            if ((seed & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (!IsDepression(seed) || lakeIds[seed] != 0) continue;
            int id = lakes.Count + 1;
            float level = drainage.SpillElevation[seed];
            int tileCount = 0;
            float depth = 0f;
            var outlets = new HashSet<int>();
            lakeIds[seed] = id;
            frontier.Enqueue(seed);

            while (frontier.TryDequeue(out int current))
            {
                if ((tileCount++ & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                depth = MathF.Max(depth, level - elevation[current]);
                int receiver = drainage.Receivers[current];
                if (receiver >= 0 && (!IsDepression(receiver) || drainage.SpillElevation[receiver] != level))
                    outlets.Add(receiver);
                int row = current / width;
                int column = current - row * width;
                for (int deltaY = -1; deltaY <= 1; deltaY++)
                {
                    int nextY = row + deltaY;
                    if ((uint)nextY >= (uint)height) continue;
                    for (int deltaX = -1; deltaX <= 1; deltaX++)
                    {
                        int nextX = column + deltaX;
                        if ((uint)nextX >= (uint)width) continue;
                        int next = nextY * width + nextX;
                        if (lakeIds[next] != 0 || !IsDepression(next) || drainage.SpillElevation[next] != level) continue;
                        lakeIds[next] = id;
                        frontier.Enqueue(next);
                    }
                }
            }
            lakes.Add(new LakeBasin(id, seed, tileCount, level, depth, Array.AsReadOnly(outlets.Order().ToArray())));
        }

        return new WaterBodyMap(ocean, lakeIds, lakes.AsReadOnly());

        bool IsDepression(int index) => !ocean[index] && drainage.SpillElevation[index] > elevation[index];
    }
}