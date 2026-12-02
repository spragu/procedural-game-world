using ProceduralWorld.Core.Noise;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.World.Hydrology;

internal static class HydrologyPlanner
{
    public static WorldHydrology Build(WorldGenerationOptions options, float[] elevation, byte[] moisture,
        ushort[] shoreDistance, byte[] flow, bool[] lake, CancellationToken cancellationToken)
    {
        int width = options.Width;
        int height = options.Height;
        var ocean = OceanMask.Build(width, height, elevation, options.SeaLevel, cancellationToken);
        var drainage = DrainageMap.Build(width, height, elevation, ocean, options.SeaLevel, cancellationToken);
        var bodies = WaterBodyMap.Build(width, height, elevation, options.SeaLevel, drainage, ocean, cancellationToken);
        int breached = DepressionBreacher.Carve(width, height, elevation, options.SeaLevel, drainage, bodies, cancellationToken);
        if (breached > 0)
        {
            drainage = DrainageMap.Build(width, height, elevation, ocean, options.SeaLevel, cancellationToken);
            bodies = WaterBodyMap.Build(width, height, elevation, options.SeaLevel, drainage, ocean, cancellationToken);
        }
        var channels = new List<int>();
        var path = new List<int>();
        var sources = new List<TilePosition>();
        var mouths = new HashSet<int>();
        var junctions = new List<TilePosition>();
        float mapRelative = WorldGenerationScale.MapRelativeFactor(width, height);
        float tileArea = mapRelative * mapRelative;
        float tileSize = options.GetWorldScale(width, height).TileSize;
        float tilesPerUnit = WorldGenerationScale.WorldUnitFactor(tileSize) / 2f;
        int maximumDiameter = Math.Max(width, height) * 2;
        int lakeTiles = 0;
        int oceanTiles = 0;
        for (int index = 0; index < elevation.Length; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            lake[index] = bodies.LakeIds[index] != 0;
            if (lake[index]) lakeTiles++;
            if (bodies.Ocean[index]) oceanTiles++;
        }

        foreach (var basin in bodies.Lakes)
            foreach (int outlet in basin.Outlets)
                AddChannel(outlet);

        int riverCount = Math.Min(options.RiverCount, 20_000);
        int minimumLength = Math.Max(3, (int)MathF.Ceiling(12f * mapRelative));
        float spacing = Math.Max(2f, MathF.Sqrt((float)elevation.Length / Math.Max(1, riverCount)) * 0.5f);
        float spacingSquared = spacing * spacing;
        int cellSize = Math.Max(1, (int)(spacing / 2f));
        int cellRadius = (int)MathF.Ceiling(spacing / cellSize);
        int gridWidth = (width + cellSize - 1) / cellSize;
        int gridHeight = (height + cellSize - 1) / cellSize;
        var sourceGrid = new int[gridWidth * gridHeight];
        Array.Fill(sourceGrid, -1);
        var candidates = new List<int>();
        foreach (int index in CandidateGrid.Indices(width, height, 250_000, cancellationToken))
        {
            if (drainage.Receivers[index] < 0 || elevation[index] < options.SeaLevel + 0.16f || lake[index] || bodies.Ocean[index] ||
                moisture[index] < 76 || shoreDistance[index] < 6f * mapRelative) continue;
            candidates.Add(index);
        }
        var random = new SplitMix64(WorldSeedStreams.Stream(options, "hydrology.river-sources", unchecked((ulong)options.Seed * 0x2545F4914F6CDD1DUL + 11UL)));
        for (int candidate = 0; candidate < candidates.Count && sources.Count < riverCount; candidate++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int shuffled = candidate + (int)(random.NextUInt() % (uint)(candidates.Count - candidate));
            (candidates[candidate], candidates[shuffled]) = (candidates[shuffled], candidates[candidate]);
            int source = candidates[candidate];
            if (flow[source] != 0) continue;
            var position = Position(source);
            int cellX = position.X / cellSize;
            int cellY = position.Y / cellSize;
            bool tooClose = false;
            for (int gridY = Math.Max(0, cellY - cellRadius); gridY <= Math.Min(gridHeight - 1, cellY + cellRadius) && !tooClose; gridY++)
            {
                for (int gridX = Math.Max(0, cellX - cellRadius); gridX <= Math.Min(gridWidth - 1, cellX + cellRadius); gridX++)
                {
                    int existing = sourceGrid[gridY * gridWidth + gridX];
                    if (existing < 0) continue;
                    float deltaX = existing % width - position.X;
                    float deltaY = existing / width - position.Y;
                    if (deltaX * deltaX + deltaY * deltaY >= spacingSquared) continue;
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;
            Trace(source);
            if (path.Count < minimumLength) continue;
            sources.Add(position);
            sourceGrid[cellY * gridWidth + cellX] = source;
            CommitPath();
        }

        int largestCatchment = 0;
        foreach (int index in channels)
        {
            int receiver = drainage.Receivers[index];
            if (receiver >= 0 && !bodies.Ocean[receiver]) flow[receiver]++;
            if (!lake[index]) largestCatchment = Math.Max(largestCatchment, drainage.CatchmentArea[index]);
        }
        foreach (int index in channels)
            if (!lake[index] && flow[index] >= 3) junctions.Add(Position(index));

        foreach (int index in channels)
        {
            cancellationToken.ThrowIfCancellationRequested();
            float catchment = drainage.CatchmentArea[index] / tileArea;
            float strength = 1f - MathF.Exp(-catchment / 160f);
            byte volume = (byte)Math.Clamp(32 + (int)(strength * 223f), 32, 255);
            flow[index] = Math.Max(flow[index], volume);
            if (lake[index]) continue;

            float widthInUnits = ChannelWidthInWorldUnits(catchment, volume);
            int diameter = Math.Max(1, (int)Math.Min(maximumDiameter,
                MathF.Round(widthInUnits * tilesPerUnit, MidpointRounding.AwayFromZero)));
            float radius = diameter / 2f;
            float radiusSquared = radius * radius;
            int extent = diameter / 2 + 1;
            int row = index / width;
            int column = index - row * width;
            float shiftX = 0f;
            float shiftY = 0f;
            if ((diameter & 1) == 0)
            {
                // A half-tile bank offset gives even-width channels their full cross section.
                int receiver = drainage.Receivers[index];
                shiftX = receiver < 0 ? 0.5f : (receiver / width - row) * 0.5f;
                shiftY = receiver < 0 ? 0f : (column - receiver % width) * 0.5f;
            }
            for (int nextY = Math.Max(0, row - extent); nextY <= Math.Min(height - 1, row + extent); nextY++)
            {
                float deltaY = nextY - row - shiftY;
                for (int nextX = Math.Max(0, column - extent); nextX <= Math.Min(width - 1, column + extent); nextX++)
                {
                    float deltaX = nextX - column - shiftX;
                    if (deltaX * deltaX + deltaY * deltaY > radiusSquared) continue;
                    int next = nextY * width + nextX;
                    if (bodies.Ocean[next] || lake[next]) continue;
                    flow[next] = Math.Max(flow[next], volume);
                }
            }
        }

        int riverTiles = 0;
        int streamTiles = 0;
        for (int index = 0; index < elevation.Length; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (flow[index] < 32 || lake[index]) continue;
            if (flow[index] >= 128) riverTiles++;
            else streamTiles++;
            float incision = 0.002f + flow[index] / 255f * 0.004f;
            elevation[index] = MathF.Max(options.SeaLevel + 0.00003f, elevation[index] - incision);
            moisture[index] = Math.Max(moisture[index], (byte)192);
        }

        var lakes = bodies.Lakes.Select(basin => new WorldLake(basin.Id, Position(basin.Seed),
            basin.TileCount, basin.SurfaceElevation,
            Array.AsReadOnly(basin.Outlets.Select(Position).ToArray()))).ToArray();
        return new WorldHydrology(sources.AsReadOnly(), Array.AsReadOnly(mouths.Order().Select(Position).ToArray()),
            junctions.AsReadOnly(), Array.AsReadOnly(lakes), oceanTiles, riverTiles, lakeTiles, largestCatchment, breached, streamTiles);

        TilePosition Position(int index) => new(index % width, index / width);

        void Trace(int source)
        {
            path.Clear();
            int current = source;
            while (current >= 0 && !bodies.Ocean[current] && flow[current] == 0)
            {
                if ((path.Count & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                path.Add(current);
                current = drainage.Receivers[current];
            }
        }

        void CommitPath()
        {
            foreach (int index in path)
            {
                flow[index] = 1;
                channels.Add(index);
                int receiver = drainage.Receivers[index];
                if (receiver >= 0 && bodies.Ocean[receiver]) mouths.Add(index);
            }
        }

        void AddChannel(int source)
        {
            Trace(source);
            CommitPath();
        }
    }

    private static float ChannelWidthInWorldUnits(float catchment, byte volume) => volume < 128
        ? 2f
        : catchment switch
        {
            >= 8_000f => 16f,
            >= 1_500f => 8f,
            >= 400f => 6f,
            _ => 4f,
        };
}
