using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using ProceduralWorld.Core.Noise;
using ProceduralWorld.Core.Threading;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Core.World.Hydrology;

namespace ProceduralWorld.Core.World;

/// <summary>
/// The full world generation pipeline.
///
/// Passes, in order:
///  1. Continent mask      - warped radial falloff that guarantees open ocean on every edge.
///  2. Elevation           - domain-warped fBm plus a ridged mountain fractal biased inland.
///  3. Sea-level calibration - elevation is remapped so the target water fraction lands
///                            exactly on <see cref="WorldGenerationOptions.SeaLevel"/>.
///  4. Slope + shore distance - chamfer distance transform from boundary-connected ocean.
///  5. Temperature         - latitude banding, elevation lapse rate, maritime moderation.
///  6. Moisture            - billowed fBm, coastal humidity and a west-to-east rain shadow.
///  7. Hydrology           - watershed drainage, spill-contour lakes, and catchment-fed rivers.
///  8. Danger              - warped centre-proximity field driving the difficulty gradient.
///  9. Classification      - per-tile biome via <see cref="BiomeClassifier"/>.
///
/// Scaling notes for extra-large worlds (up to 4096x4096 = 16.7M tiles):
///  * Every per-pixel pass is row-parallel via <see cref="RowPartitioner"/>, which
///    uses dedicated threads rather than the thread pool. Noise sampling is pure and
///    each pass only writes its own row, so this is safe and scales with core count.
///    Note that generation must therefore be started off the WebAssembly main thread.
///  * Terrain fields are quantised where practical, and one float buffer is recycled
///    across passes. Watershed drainage also requires temporary receiver, spill,
///    catchment and basin layers; allocated bytes are not a peak-memory estimate.
///  * Small-map smoothing uses row history. Larger elevation kernels reuse the
///    existing scratch field with only a width-sized accumulator allocation.
/// </summary>
public static class WorldGenerator
{
    public const int AlgorithmVersion = WorldFormatVersions.Generator;

    internal static int VersionFor(WorldGenerationOptions options) => options switch
    {
        { PrevailingWind: not WindDirection.WestToEast } => 19,
        { SeedStreams: SeedStreamVersion.NamedV1 } => 18,
        { UseFordsAndWaterfalls: true } => 17,
        { UseCoarseSimulation: true } => 16,
        { TerrainLayout: WorldTerrainLayout.Frontier } => 15,
        { TerrainLayout: WorldTerrainLayout.IslandChain } => 14,
        { TerrainLayout: WorldTerrainLayout.Caldera } => 13,
        { TerrainLayout: WorldTerrainLayout.SpineRange } => 12,
        { TerrainLayout: WorldTerrainLayout.TwinPeaks } => 11,
        { DangerSources: not null } => 10,
        { Terraces.OpenPasses: true } => 9,
        { Terraces: not null } => 8,
        _ => AlgorithmVersion,
    };

    /// <summary>
    /// Per-pass wall-clock timings from the most recent <see cref="Generate"/> call.
    /// Concurrent callers should use <see cref="GenerateDetailed"/> for per-call timings.
    /// </summary>
    public static IReadOnlyList<(string Pass, long Milliseconds)> LastTimings => Volatile.Read(ref _lastTimings);

    private static IReadOnlyList<(string Pass, long Milliseconds)> _lastTimings = [];

    public static WorldMap Generate(WorldGenerationOptions options)
    {
        var result = GenerateDetailed(options);
        Volatile.Write(ref _lastTimings, Array.AsReadOnly(
            result.Timings.Select(timing => (timing.Pass, timing.Milliseconds)).ToArray()));
        return result.Map;
    }

    public static WorldGenerationResult GenerateDetailed(
        WorldGenerationOptions options,
        WorldGenerationExecutionOptions? execution = null,
        IProgress<WorldGenerationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        options = WorldArchetypes.Configure(options);
        var gameplayProfile = options.GetGameplayProfile();
        if (gameplayProfile != options.Gameplay)
            options = options with { Gameplay = gameplayProfile };
        options.Validate();
        execution ??= new WorldGenerationExecutionOptions();
        execution.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        if (options.UseCoarseSimulation) return CoarseWorldProjection.Generate(options, execution, progress, cancellationToken);

        int w = options.Width;
        int h = options.Height;

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var fields = new Fields(w, h, execution.MaxDegreeOfParallelism, cancellationToken);

        bool openPasses = options.Gameplay is not null && options.Terraces is { OpenPasses: true };
        bool caldera = options.TerrainLayout == WorldTerrainLayout.Caldera;
        bool islandChain = options.TerrainLayout == WorldTerrainLayout.IslandChain;
        int passCount = 9 + (options.Gameplay is null ? 0 : GameplayPlanner.PassCount) + (options.Terraces is null ? 0 : 1)
            + (caldera || islandChain ? 2 : 0) + (options.UseFordsAndWaterfalls && options.Terraces is not null && options.RiverCount != 0 ? 1 : 0)
            + (options.Gameplay?.UseBiomeProvinces == true ? 1 : 0)
            + (options.Gameplay?.ExtraObstacles.HasFlag(WorldObstacleLayers.SignatureBiomes) == true ? 1 : 0);
        var timings = new List<GenerationPassTiming>(passCount);
        var generationPasses = new List<GenerationPassVersion>(passCount);

        void Time(string name, int version, Action pass)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new WorldGenerationProgress(name, timings.Count, passCount));
            cancellationToken.ThrowIfCancellationRequested();
            long from = clock.ElapsedMilliseconds;
            pass();
            cancellationToken.ThrowIfCancellationRequested();
            timings.Add(new GenerationPassTiming(name, clock.ElapsedMilliseconds - from));
            generationPasses.Add(new GenerationPassVersion(name, version));
            progress?.Report(new WorldGenerationProgress(name, timings.Count, passCount));
            cancellationToken.ThrowIfCancellationRequested();
        }

        RunLandmassPasses(options, fields, (name, version, pass, _) => Time(name, version, pass));
        Time("slope+shore", 1, () => BuildSlopeAndShore(options, fields));
        Time("temperature", 1, () => BuildTemperature(options, fields));
        Time("moisture", options.PrevailingWind == WindDirection.WestToEast ? 2 : 3, () => BuildMoisture(options, fields));

        WorldHydrology? hydrology = null;
        Time("hydrology", 2, () => hydrology = BuildHydrology(options, fields));

        Time("danger", options.DangerSources is null ? 1 : 2, () => BuildDanger(options, fields));

        var tiles = GC.AllocateUninitializedArray<WorldTile>(w * h);
        Time("classify", 4, () => Classify(options, fields, tiles));
        if (caldera) Time("caldera causeways", 1, () => BuildCalderaCauseways(fields, tiles));
        if (islandChain) Time("island causeways", 1, () => BuildIslandCauseways(fields, tiles));

        int layoutVersion = WorldRecipe.LayoutVersion(options) ?? GameplayWorld.LayoutVersion;
        var map = new WorldMap(options, tiles, generatorVersion: VersionFor(options), gameplayLayoutVersion: layoutVersion);
        if (!openPasses && options.Terraces is { } terraceOptions)
            Time("cliff terraces", 1, () => TerraceTerrain.Apply(map, tiles, terraceOptions, cancellationToken));
        GameplayWorld? gameplay = null;
        GameplayConstructionProfile? constructionProfile = null;
        if (options.Gameplay is { } profile)
        {
            var planningTerrain = openPasses
                ? new WorldMap(options with { Terraces = null }, tiles, generatorVersion: VersionFor(options), gameplayLayoutVersion: layoutVersion)
                : map;
            constructionProfile = new();
            gameplay = GameplayPlanner.Build(planningTerrain, tiles, profile, cancellationToken, Time, execution.ObstacleRules,
                terracedTerrain: openPasses ? map : null, constructionProfile: constructionProfile);
        }
        if (options.UseFordsAndWaterfalls && options.Terraces is not null && options.RiverCount != 0)
        {
            Time("waterfalls", 1, () =>
            {
                if (hydrology is { } water)
                    hydrology = water with { Waterfalls = WaterfallPlanner.Find(map, cancellationToken) };
            });
        }

        clock.Stop();
        return new WorldGenerationResult(map, timings, clock.Elapsed, fields.MaxDegreeOfParallelism, gameplay, hydrology, generationPasses)
        {
            GameplayConstructionTimings = constructionProfile?.Snapshot() ?? [],
        };
    }

    private static void RunLandmassPasses(
        WorldGenerationOptions options,
        Fields fields,
        Action<string, int, Action, float[]> run)
    {
        run("mask", 1, () => BuildContinentMaskV1(options, fields), fields.Scratch);
        run("elevation", options.TerrainLayout is null ? 1 : 2, () => BuildElevationV1(options, fields), fields.Elevation);
        run("sea level", 1, () => CalibrateSeaLevelV1(options, fields), fields.Elevation);
        if (options.TerrainLayout == WorldTerrainLayout.Caldera)
            run("caldera basin", 1, () => ShapeCaldera(options, fields), fields.Elevation);
        if (options.TerrainLayout == WorldTerrainLayout.IslandChain)
            run("island channels", 1, () => ShapeIslandChain(options, fields), fields.Elevation);
    }

    private static void ShapeCaldera(WorldGenerationOptions options, Fields fields)
    {
        int extent = Math.Max(fields.Width, fields.Height);
        fields.ForEachRow(y =>
        {
            float dy = (y + .5f - fields.Height * .5f) / extent;
            int row = y * fields.Width;
            for (int x = 0; x < fields.Width; x++)
            {
                float dx = (x + .5f - fields.Width * .5f) / extent;
                float radius = MathF.Sqrt(dx * dx + dy * dy);
                if (radius >= .183f) continue;
                int index = row + x;
                fields.Elevation[index] = WorldArchetypes.CalderaElevation(fields.Elevation[index], options.SeaLevel, radius);
            }
        });
    }

    private static void BuildCalderaCauseways(Fields fields, WorldTile[] tiles)
    {
        int extent = Math.Max(fields.Width, fields.Height);
        fields.ForEachRow(y =>
        {
            float dy = MathF.Abs(y + .5f - fields.Height * .5f) / extent;
            if (dy > .14f) return;
            int row = y * fields.Width;
            for (int x = 0; x < fields.Width; x++)
            {
                float dx = MathF.Abs(x + .5f - fields.Width * .5f) / extent;
                if (MathF.Min(dx, dy) > .014f) continue;
                float distance = MathF.Max(dx, dy);
                if (distance is < .05f or > .14f) continue;
                int index = row + x;
                if (Biomes.Get(tiles[index].Biome).IsWater)
                    tiles[index] = tiles[index].WithBiome(BiomeId.RiverBridge);
            }
        });
    }

    private static void ShapeIslandChain(WorldGenerationOptions options, Fields fields)
    {
        float aspectRatio = fields.Height / (float)fields.Width;
        fields.ForEachRow(y =>
        {
            float v = (y + .5f) / fields.Height;
            int row = y * fields.Width;
            for (int x = 0; x < fields.Width; x++)
            {
                int index = row + x;
                float u = (x + .5f) / fields.Width;
                fields.Elevation[index] = WorldArchetypes.IslandChainElevation(fields.Elevation[index], options.SeaLevel, u, v, aspectRatio);
            }
        });
    }

    private static void BuildIslandCauseways(Fields fields, WorldTile[] tiles)
    {
        fields.ForEachRow(y =>
        {
            float v = (y + .5f) / fields.Height;
            int row = y * fields.Width;
            for (int x = 0; x < fields.Width; x++)
            {
                int index = row + x;
                float u = (x + .5f) / fields.Width;
                if (WorldArchetypes.IslandCauseway(u, v) && Biomes.Get(tiles[index].Biome).IsWater)
                    tiles[index] = tiles[index].WithBiome(BiomeId.RiverBridge);
            }
        });
    }

    internal static IReadOnlyList<(string Pass, string Fingerprint)> FingerprintLandmass(WorldGenerationOptions options)
    {
        options.Validate();
        var fields = new Fields(options.Width, options.Height, 1, CancellationToken.None);
        var fingerprints = new List<(string Pass, string Fingerprint)>();
        RunLandmassPasses(options, fields, (name, _, pass, cells) =>
        {
            pass();
            fingerprints.Add((name, FingerprintCells(cells)));
        });
        return fingerprints;
    }

    private static string FingerprintCells(ReadOnlySpan<float> cells)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        const int cellsPerBlock = 256;
        Span<byte> bytes = stackalloc byte[cellsPerBlock * sizeof(float)];
        while (!cells.IsEmpty)
        {
            int count = Math.Min(cells.Length, cellsPerBlock);
            for (int i = 0; i < count; i++)
                BinaryPrimitives.WriteSingleLittleEndian(bytes[(i * sizeof(float))..], cells[i]);
            hash.AppendData(bytes[..(count * sizeof(float))]);
            cells = cells[count..];
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // ------------------------------------------------------------------ masks

    private static void BuildContinentMaskV1(WorldGenerationOptions o, Fields f)
    {
        int w = f.Width, h = f.Height;

        var warpA = new FractalNoise(WorldSeedStreams.Noise(o, "mask.warp-x", 101), octaves: 3, frequency: 1.6f);
        var warpB = new FractalNoise(WorldSeedStreams.Noise(o, "mask.warp-y", 202), octaves: 3, frequency: 1.6f);
        var lobes = new FractalNoise(WorldSeedStreams.Noise(o, "mask.lobes", 303), octaves: 4, frequency: 2.1f);
        var islands = new FractalNoise(WorldSeedStreams.Noise(o, "mask.islands", 404), octaves: 3, frequency: 4.4f);

        (float inner, float outer) = o.Shape switch
        {
            ContinentShape.Island => (0.10f, 0.80f),
            ContinentShape.Archipelago => (0.05f, 1.00f),
            _ => (0.34f, 0.96f),
        };

        float invW = 1f / (w - 1);
        float invH = 1f / (h - 1);
        float relativeWidth = w / (float)Math.Max(w, h);
        float relativeHeight = h / (float)Math.Max(w, h);

        // Scratch doubles as the continent mask; it is consumed by BuildElevation
        // and then recycled as a working buffer by later passes.
        var mask = f.Scratch;
        var proximity = f.Proximity;

        f.ForEachRow(y =>
        {
            float v = y * invH;
            float ny = v * 2f - 1f;
            int row = y * w;

            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                float u = x * invW;
                float nx = u * 2f - 1f;

                // Warp the sampling position so the falloff is not a clean ellipse.
                float wx = u + warpA.Sample(u, v) * o.CoastWarp * 0.5f;
                float wy = v + warpB.Sample(u, v) * o.CoastWarp * 0.5f;

                // Blend a euclidean and a chebyshev metric: pure euclidean gives a
                // circle, pure chebyshev gives a square, the mix reads as a landmass.
                float euclid = MathF.Sqrt(nx * nx + ny * ny) * 0.7071f;
                float cheby = MathF.Max(MathF.Abs(nx), MathF.Abs(ny));
                float d = euclid * 0.55f + cheby * 0.45f;

                // Push the coastline in and out with low-frequency lobes.
                d += lobes.Sample(wx * 1.3f, wy * 1.3f) * o.CoastWarp;

                float m = 1f - SmoothStep(inner, outer, d);

                if (o.Shape == ContinentShape.Archipelago)
                {
                    float blob = islands.Sample01(wx * 1.7f, wy * 1.7f);
                    float fragments = SmoothStep(0.34f, 0.62f, blob);
                    if (o.Gameplay is { } gameplay)
                    {
                        float requiredSpan = gameplay.MinimumLandmarkDistance * 2f + gameplay.ArenaRadius * 4f +
                            (gameplay.MinimumRouteWidth + gameplay.ArenaExitWidth) * 4f +
                            gameplay.CoastalLandingCount * (gameplay.ArenaRadius + gameplay.MinimumRouteWidth * 2f);
                        float reach = Math.Clamp(requiredSpan / gameplay.WorldExtent, 0.22f, 0.6f);
                        float physicalX = nx * relativeWidth;
                        float physicalY = ny * relativeHeight;
                        float expeditionIsland = 1f - SmoothStep(reach * 0.6f, reach, MathF.Sqrt(physicalX * physicalX + physicalY * physicalY));
                        fragments = Lerp(fragments, 1f, expeditionIsland);
                    }
                    m *= fragments;
                }

                // Hard guarantee: the outer rim is always open ocean, no matter what
                // the noise says. Distance to the nearest border, normalised.
                float border = MathF.Min(MathF.Min(u, 1f - u), MathF.Min(v, 1f - v));
                float rim = o.OceanRim <= 0f ? 1f : SmoothStep(0f, o.OceanRim, border);
                m *= rim;

                mask[i] = Math.Clamp(m, 0f, 1f);
                // Centre proximity before warping; reused by the danger field.
                proximity[i] = Math.Clamp(1f - d, 0f, 1f);
            }
        });
    }

    // ------------------------------------------------------------- elevation

    private static void BuildElevationV1(WorldGenerationOptions o, Fields f)
    {
        int w = f.Width, h = f.Height;
        float scale = MathF.Max(0.25f, o.TerrainScale);

        var baseNoise = new FractalNoise(WorldSeedStreams.Noise(o, "elevation.base", 11), octaves: 6, frequency: scale, lacunarity: 2.07f, gain: 0.51f);
        var warpX = new FractalNoise(WorldSeedStreams.Noise(o, "elevation.warp-x", 12), octaves: 2, frequency: scale * 0.55f);
        var warpY = new FractalNoise(WorldSeedStreams.Noise(o, "elevation.warp-y", 13), octaves: 2, frequency: scale * 0.55f);
        var ridges = new FractalNoise(WorldSeedStreams.Noise(o, "elevation.ridges", 14), octaves: 5, frequency: scale * 0.85f, lacunarity: 2.11f, gain: 0.55f);
        var detail = new FractalNoise(WorldSeedStreams.Noise(o, "elevation.detail", 15), octaves: 2, frequency: scale * 4.5f, gain: 0.45f);

        float invW = 1f / (w - 1);
        float invH = 1f / (h - 1);

        var mask = f.Scratch;
        var proximity = f.Proximity;
        var elevation = f.Elevation;

        f.ForEachRow(y =>
        {
            float v = y * invH;
            int row = y * w;

            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                float u = x * invW;

                float m = mask[i];

                float baseH = baseNoise.Warped(u, v, warpX, warpY, o.CoastWarp * 0.55f) * 0.5f + 0.5f;

                // Mountains concentrate inland: the ridged fractal is weighted by
                // centre proximity, which is what puts the endgame peaks in the core.
                float inland = proximity[i];
                float mountainWeight = 0.30f + 0.70f * inland * inland;
                float ridge = ridges.Ridged(u * 1.05f, v * 1.05f);
                ridge = ridge * ridge * (3f - 2f * ridge); // sharpen the spines

                float land = baseH * 0.72f + 0.34f;
                land += ridge * o.MountainStrength * mountainWeight;
                land += detail.Sample(u, v) * 0.035f;
                if (o.TerrainLayout is { } layout) land += WorldArchetypes.LandRelief(layout, u, v);

                // Ocean floor still has structure so deep water is not a flat slab.
                float floor = 0.06f + baseH * 0.20f;

                elevation[i] = Lerp(floor, land, m * m * (3f - 2f * m));
            }
        });

        // Safe to clobber the mask now that every tile has consumed it.
        int smoothingRadius = ElevationSmoothing.RadiusFor(w, h);
        if (smoothingRadius == 1) SmoothInPlace(elevation, w, h, passes: 1, f.CancellationToken);
        else ElevationSmoothing.Apply(elevation, f.Scratch, w, h, smoothingRadius, f.CancellationToken);
    }

    /// <summary>
    /// Remaps elevation with a piecewise-linear curve so that exactly the target
    /// fraction of the map sits below <see cref="WorldGenerationOptions.SeaLevel"/>.
    /// This makes land/water balance stable across seeds instead of depending on
    /// whatever the noise happened to produce.
    /// </summary>
    private static void CalibrateSeaLevelV1(WorldGenerationOptions o, Fields f)
    {
        float targetWater = o.Shape switch
        {
            ContinentShape.Island => 0.60f,
            ContinentShape.Archipelago => 0.68f,
            _ => 0.50f,
        };
        targetWater = Math.Clamp(targetWater + o.OceanRim * 0.35f, 0.25f, 0.85f);

        var elevation = f.Elevation;

        // Sorting 16.7M floats to find one percentile is wasteful, and the clone
        // alone would be another 67 MB. A strided sample of at most ~400k values
        // locates the same percentile to well within quantisation error.
        int stride = Math.Max(1, elevation.Length / 400_000);
        int sampleCount = (elevation.Length + stride - 1) / stride;
        var sample = GC.AllocateUninitializedArray<float>(sampleCount);

        int s = 0;
        for (int i = 0; i < elevation.Length && s < sampleCount; i += stride)
        {
            if ((s & 1023) == 0) f.CancellationToken.ThrowIfCancellationRequested();
            sample[s++] = elevation[i];
        }

        Array.Sort(sample, 0, s);
        f.CancellationToken.ThrowIfCancellationRequested();

        float min = sample[0];
        float max = sample[s - 1];
        float pivot = sample[Math.Clamp((int)(s * targetWater), 0, s - 1)];

        if (max - min < 1e-5f) return;

        float sea = o.SeaLevel;
        float lowSpan = MathF.Max(1e-5f, pivot - min);
        float highSpan = MathF.Max(1e-5f, max - pivot);
        float lowScale = sea / lowSpan;
        float highScale = (1f - sea) / highSpan;

        int h = f.Height, w = f.Width;
        f.ForEachRow(y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                float e = elevation[i];
                elevation[i] = e <= pivot
                    ? Math.Clamp((e - min) * lowScale, 0f, sea)
                    : Math.Clamp(sea + (e - pivot) * highScale, sea, 1f);
            }
        });
    }

    // --------------------------------------------------- slope + shore distance

    private static void BuildSlope(Fields f)
    {
        int w = f.Width, h = f.Height;
        var e = f.Elevation;
        var slope = f.Slope;

        f.ForEachRow(y =>
        {
            int row = y * w;
            int up = Math.Max(0, y - 1) * w;
            int down = Math.Min(h - 1, y + 1) * w;

            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                float l = e[row + Math.Max(0, x - 1)];
                float r = e[row + Math.Min(w - 1, x + 1)];
                float u = e[up + x];
                float d = e[down + x];
                float dx = (r - l) * 0.5f;
                float dy = (d - u) * 0.5f;
                slope[i] = QuantiseSlope(MathF.Sqrt(dx * dx + dy * dy));
            }
        });

    }

    private static void BuildSlopeAndShore(WorldGenerationOptions o, Fields f)
    {
        BuildSlope(f);
        int w = f.Width, h = f.Height;
        var e = f.Elevation;

        // Two-pass 3-4 chamfer distance transform seeded from boundary-connected ocean.
        // Inherently sequential in both sweeps, so it runs on the recycled float
        // buffer and is quantised down to ushort afterwards.
        var dist = f.Scratch;
        const float Far = 1e9f;
        float sea = o.SeaLevel;
        var ocean = OceanMask.Build(w, h, e, sea, f.CancellationToken);

        f.ForEachRow(y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
                dist[row + x] = ocean[row + x] ? 0f : Far;
        });

        const float Ortho = 1f;
        const float Diag = 1.41421356f;

        for (int y = 0; y < h; y++)
        {
            f.CancellationToken.ThrowIfCancellationRequested();
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                float best = dist[i];
                if (best == 0f) continue;

                if (y > 0)
                {
                    best = MathF.Min(best, dist[i - w] + Ortho);
                    if (x > 0) best = MathF.Min(best, dist[i - w - 1] + Diag);
                    if (x < w - 1) best = MathF.Min(best, dist[i - w + 1] + Diag);
                }
                if (x > 0) best = MathF.Min(best, dist[i - 1] + Ortho);
                dist[i] = best;
            }
        }

        for (int y = h - 1; y >= 0; y--)
        {
            f.CancellationToken.ThrowIfCancellationRequested();
            int row = y * w;
            for (int x = w - 1; x >= 0; x--)
            {
                int i = row + x;
                float best = dist[i];
                if (best == 0f) continue;

                if (y < h - 1)
                {
                    best = MathF.Min(best, dist[i + w] + Ortho);
                    if (x > 0) best = MathF.Min(best, dist[i + w - 1] + Diag);
                    if (x < w - 1) best = MathF.Min(best, dist[i + w + 1] + Diag);
                }
                if (x < w - 1) best = MathF.Min(best, dist[i + 1] + Ortho);
                dist[i] = best;
            }
        }

        var shore = f.ShoreDistance;
        f.ForEachRow(y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                shore[i] = (ushort)Math.Clamp((int)dist[i], 0, ushort.MaxValue);
            }
        });
    }

    // ------------------------------------------------------------- temperature

    private static void BuildTemperature(WorldGenerationOptions o, Fields f)
    {
        int w = f.Width, h = f.Height;
        var noise = new FractalNoise(WorldSeedStreams.Noise(o, "temperature.climate", 21), octaves: 3, frequency: 1.9f);

        float invH = 1f / (h - 1);
        float invW = 1f / (w - 1);
        float sea = o.SeaLevel;
        var elevation = f.Elevation;
        var temperature = f.Temperature;

        f.ForEachRow(y =>
        {
            float v = y * invH;
            int row = y * w;

            // Latitude: 0 at the poles (top/bottom edges), 1 at the equator band.
            float lat = 1f - MathF.Abs(v * 2f - 1f);
            float band = MathF.Pow(lat, 0.85f);
            float latitudeTerm = Lerp(0.55f, band, o.LatitudeStrength);

            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                float u = x * invW;

                float t = latitudeTerm;
                t += noise.Sample(u, v) * 0.09f;

                // Lapse rate: it gets colder the higher you climb.
                float above = MathF.Max(0f, elevation[i] - sea) / MathF.Max(1e-4f, 1f - sea);
                t -= above * above * 0.62f;

                // Oceans moderate temperature toward the global mean.
                if (elevation[i] < sea) t = Lerp(t, 0.5f, 0.28f);

                t += o.TemperatureBias * 0.5f;
                temperature[i] = QuantiseUnit(t);
            }
        });
    }

    // ---------------------------------------------------------------- moisture

    private static void BuildMoisture(WorldGenerationOptions o, Fields f)
    {
        int w = f.Width, h = f.Height;
        var noise = new FractalNoise(WorldSeedStreams.Noise(o, "moisture.climate", 31), octaves: 4, frequency: 3.1f);

        float mapRelative = WorldGenerationScale.MapRelativeFactor(w, h);
        float step = 1f / mapRelative;
        float oceanRecharge = BlendForStep(0.10f, step);
        float inlandRelaxation = BlendForStep(0.006f, step);
        float inlandDrying = 0.0009f * step;
        float coastalFalloff = 0.055f * step;

        float invH = 1f / (h - 1);
        float invW = 1f / (w - 1);
        float sea = o.SeaLevel;

        var elevation = f.Elevation;
        var shore = f.ShoreDistance;
        var temperature = f.Temperature;
        var work = f.Scratch;

        // Independent lines carry humidity along the wind, recharging over water
        // and losing moisture on windward slopes.
        bool vertical = o.PrevailingWind is WindDirection.NorthToSouth or WindDirection.SouthToNorth;
        bool reversed = o.PrevailingWind is WindDirection.EastToWest or WindDirection.SouthToNorth;
        int length = vertical ? h : w;
        int stride = vertical ? w : 1;
        RowPartitioner.For(vertical ? w : h, f.MaxDegreeOfParallelism, line =>
        {
            int start = vertical ? line : line * w;
            int along = reversed ? length - 1 : 0;
            float carry = 0.85f;
            float prevElev = elevation[start + along * stride];

            for (int offset = 0; offset < length; offset++, along += reversed ? -1 : 1)
            {
                int i = start + along * stride;
                float u = (vertical ? line : along) * invW;
                float v = (vertical ? along : line) * invH;
                float elev = elevation[i];

                if (elev < sea)
                {
                    carry = Lerp(carry, 1f, oceanRecharge);
                }
                else
                {
                    float climb = MathF.Max(0f, elev - prevElev);
                    carry -= climb * 6.5f;               // orographic rainfall
                    carry -= inlandDrying;
                    carry = Lerp(carry, 0.55f, inlandRelaxation);
                }

                prevElev = elev;
                carry = Math.Clamp(carry, 0f, 1f);

                // Baseline humidity keeps the whole world from reading as scrubland;
                // the terms above then carve deserts out of it rather than the
                // other way round.
                float m = 0.22f + carry * 0.46f;
                m += noise.Billow(u, v) * 0.36f;

                // Humidity decays over the same fraction of the map at any raster size.
                m += MathF.Exp(-shore[i] * coastalFalloff) * 0.16f;

                // Cold air holds less water.
                m *= 0.76f + temperature[i] * (1f / 255f) * 0.24f;

                work[i] = Math.Clamp(m + o.MoistureBias * 0.5f, 0f, 1f);
            }
        }, f.CancellationToken);

        int smoothingStride = Math.Max(1, (int)MathF.Round(mapRelative));
        float smoothingBlend = 0.55f * Math.Min(1f, mapRelative * mapRelative);
        SmoothInPlace(work, w, h, passes: 1, f.CancellationToken, smoothingStride, smoothingBlend);

        var moisture = f.Moisture;
        f.ForEachRow(y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                moisture[i] = QuantiseUnit(work[i]);
            }
        });
    }

    // --------------------------------------------------------------- hydrology

    private static WorldHydrology? BuildHydrology(WorldGenerationOptions options, Fields fields)
    {
        if (options.RiverCount <= 0) return null;
        var hydrology = HydrologyPlanner.Build(options, fields.Elevation, fields.Moisture,
            fields.ShoreDistance, fields.RiverFlow, fields.Lake, fields.CancellationToken);
        BuildSlope(fields);
        return hydrology;
    }

    // ------------------------------------------------------------------ danger

    private static void BuildDanger(WorldGenerationOptions o, Fields f)
    {
        int w = f.Width, h = f.Height;

        var warp = new FractalNoise(WorldSeedStreams.Noise(o, "danger.warp", 41), octaves: 4, frequency: 2.4f);
        var grain = new FractalNoise(WorldSeedStreams.Noise(o, "danger.grain", 42), octaves: 2, frequency: 7.5f);

        float invW = 1f / (w - 1);
        float invH = 1f / (h - 1);
        float sea = o.SeaLevel;

        var elevation = f.Elevation;
        var proximity = f.Proximity;
        var work = f.Scratch;
        var sources = o.DangerSources is [{ IsCenteredRadial: true }] ? null : o.DangerSources;
        float widthRatio = w / (float)Math.Max(w, h);
        float heightRatio = h / (float)Math.Max(w, h);

        f.ForEachRow(y =>
        {
            float v = y * invH;
            int row = y * w;

            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                float u = x * invW;

                // Centre proximity, made lumpy so danger rings follow the terrain
                // instead of drawing perfect circles.
                float baseProximity = proximity[i];
                float warpOffset = warp.Sample(u, v) * o.DifficultyWarp * 0.35f;
                float grainOffset = grain.Sample(u, v) * o.DifficultyWarp * 0.06f;
                float d;
                if (sources is null)
                {
                    float p = Math.Clamp(baseProximity + warpOffset + grainOffset, 0f, 1f);
                    d = MathF.Pow(p, o.DifficultyCurve);
                }
                else
                {
                    baseProximity = 0f;
                    d = 0f;
                    for (int sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
                    {
                        var source = sources[sourceIndex];
                        float distance = MathF.Sqrt(source.DistanceSquared(u, v, widthRatio, heightRatio));
                        float raw = MathF.Max(0f, 1f - distance / source.Falloff!.Value);
                        baseProximity = MathF.Max(baseProximity, raw);
                        float p = Math.Clamp(raw + (warpOffset + grainOffset) * raw, 0f, 1f);
                        d = MathF.Max(d, MathF.Pow(p, o.DifficultyCurve) * source.Strength);
                    }
                }

                // Altitude is its own hazard: peaks are dangerous wherever they are.
                float above = MathF.Max(0f, elevation[i] - sea) / MathF.Max(1e-4f, 1f - sea);
                d = MathF.Max(d, above * above * 0.82f);

                // Open ocean far from land is its own late-game frontier, but the
                // safe coastal shelf must stay gentle.
                if (elevation[i] < sea)
                    d = MathF.Min(d, 0.30f + baseProximity * 0.20f);
                else if (o.TerrainLayout == WorldTerrainLayout.IslandChain)
                    d = WorldArchetypes.IslandDanger((x + .5f) / w, d);
                else if (o.TerrainLayout == WorldTerrainLayout.Frontier)
                    d = WorldArchetypes.FrontierDanger((x + .5f) / w, d);

                work[i] = Math.Clamp(d * o.DifficultyStrength, 0f, 1f);
            }
        });

        SmoothInPlace(work, w, h, passes: 2, f.CancellationToken);

        var danger = f.Danger;
        f.ForEachRow(y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                danger[i] = QuantiseUnit(work[i]);
            }
        });
    }

    // -------------------------------------------------------------- classify

    private static void Classify(WorldGenerationOptions o, Fields f, WorldTile[] tiles)
    {
        int w = f.Width, h = f.Height;
        float mapRelative = WorldGenerationScale.MapRelativeFactor(w, h);
        float tileSize = o.GetWorldScale(w, h).TileSize;

        var jitter = new FractalNoise(WorldSeedStreams.Noise(o, "biome.transition", 9931), octaves: 2, frequency: 11f, lacunarity: 2.13f, gain: 0.55f);
        var reef = new FractalNoise(WorldSeedStreams.Noise(o, "biome.reef", 5501), octaves: 2, frequency: 6.5f);

        float invW = 1f / w;
        float invH = 1f / h;
        const float Inv255 = 1f / 255f;

        var elevation = f.Elevation;
        var temperature = f.Temperature;
        var moisture = f.Moisture;
        var shore = f.ShoreDistance;
        var slope = f.Slope;
        var river = f.RiverFlow;
        var danger = f.Danger;
        var lake = f.Lake;

        var calibrated = LandClimateCalibration.Build(o, elevation, lake, river, temperature, moisture, f.CancellationToken);
        f.ForEachRow(y =>
        {
            float ny = y * invH;
            int row = y * w;

            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                float nx = x * invW;

                float elev = elevation[i];
                float physicalTemperature = temperature[i] * Inv255;
                bool isLand = LandClimateCalibration.IsLand(elev, o.SeaLevel, lake[i], river[i]);
                float temp = isLand ? calibrated.Temperature[temperature[i]] * Inv255 : physicalTemperature;
                float moist = (isLand ? calibrated.Moisture[moisture[i]] : moisture[i]) * Inv255;
                float shoreDist = shore[i];
                float slopeValue = DequantiseSlope(slope[i]);
                float riverFlow = river[i] * Inv255;
                float dangerValue = danger[i] * Inv255;

                var sample = new ClimateSample(
                    Elevation: elev,
                    Temperature: temp,
                    Moisture: moist,
                    ShoreDistance: shoreDist,
                    Slope: slopeValue,
                    RiverFlow: riverFlow,
                    IsLake: lake[i],
                    Reef: reef.Sample01(nx, ny),
                    Jitter: jitter.Sample(nx, ny),
                    Danger: dangerValue,
                    Volcanism: 0f);

                tiles[i] = new WorldTile(
                    BiomeClassifier.Classify(sample, o, mapRelative, tileSize, physicalTemperature, applyDangerOverride: false),
                    elev,
                    temp,
                    moist,
                    shoreDist,
                    riverFlow,
                    slopeValue,
                    dangerValue);
            }
        });
        DangerBiomeAllocation.Apply(o, tiles, danger, f.CancellationToken);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Blends a three-by-three kernel in place. The row history holds the original
    /// samples above the current row. Rows below it are still available in the source.
    /// </summary>
    private static void SmoothInPlace(
        float[] data, int w, int h, int passes, CancellationToken cancellationToken,
        int stride = 1, float blend = 0.55f)
    {
        if (passes <= 0 || h < 3 || w < 3) return;

        var history = new float[stride + 1][];
        for (int i = 0; i < history.Length; i++)
            history[i] = new float[w];

        for (int p = 0; p < passes; p++)
        {
            for (int y = 0; y < h; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int row = y * w;
                var currentRow = history[y % history.Length];
                Array.Copy(data, row, currentRow, 0, w);

                var top = history[Math.Max(0, y - stride) % history.Length];
                int bottomRow = Math.Min(h - 1, y + stride);
                float[] bottom = bottomRow == y ? currentRow : data;
                int bottomOffset = bottomRow == y ? 0 : bottomRow * w;

                for (int x = 0; x < w; x++)
                {
                    int xl = Math.Max(0, x - stride);
                    int xr = Math.Min(w - 1, x + stride);

                    float sum =
                        top[xl] + top[x] + top[xr] +
                        currentRow[xl] + currentRow[x] + currentRow[xr] +
                        bottom[bottomOffset + xl] + bottom[bottomOffset + x] + bottom[bottomOffset + xr];

                    data[row + x] = Lerp(currentRow[x], sum * (1f / 9f), blend);
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte QuantiseUnit(float v) => (byte)(Math.Clamp(v, 0f, 1f) * 255f + 0.5f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ushort QuantiseSlope(float v) =>
        (ushort)Math.Clamp((int)(v * 8192f + 0.5f), 0, ushort.MaxValue);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float DequantiseSlope(ushort v) => v * (1f / 8192f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float BlendForStep(float amount, float step) =>
        step == 1f ? amount : 1f - MathF.Pow(1f - amount, step);

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        if (edge1 - edge0 < 1e-6f) return x < edge0 ? 0f : 1f;
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// Scratch buffers shared by every generation pass.
    ///
    /// Types are chosen for footprint, not convenience: at 4096x4096 the difference
    /// between float and byte for a single field is 50 MB. <see cref="Scratch"/> is
    /// deliberately recycled - it starts life as the continent mask, then serves as
    /// the distance-transform buffer, then as the moisture and danger accumulators.
    /// </summary>
    private sealed class Fields
    {
        public Fields(int width, int height, int maxDegreeOfParallelism, CancellationToken cancellationToken)
        {
            Width = width;
            Height = height;
            CancellationToken = cancellationToken;
            int n = width * height;

            // Fully overwritten before first read - skip the zeroing pass.
            Elevation = GC.AllocateUninitializedArray<float>(n);
            Proximity = GC.AllocateUninitializedArray<float>(n);
            Scratch = GC.AllocateUninitializedArray<float>(n);
            Temperature = GC.AllocateUninitializedArray<byte>(n);
            Moisture = GC.AllocateUninitializedArray<byte>(n);
            ShoreDistance = GC.AllocateUninitializedArray<ushort>(n);
            Slope = GC.AllocateUninitializedArray<ushort>(n);

            // Accumulated into, so these must start zeroed.
            RiverFlow = new byte[n];
            Lake = new bool[n];
            Danger = new byte[n];

            // On a small map the fork/join overhead outweighs the work, so stay serial.
            MaxDegreeOfParallelism = n >= 65_536 && height >= 64
                ? Math.Min(maxDegreeOfParallelism, Environment.ProcessorCount)
                : 1;
        }

        public int Width { get; }
        public int Height { get; }

        public CancellationToken CancellationToken { get; }

        public void ForEachRow(Action<int> body) =>
            RowPartitioner.For(Height, MaxDegreeOfParallelism, body, CancellationToken);

        /// <summary>Thread count used by every row-parallel pass.</summary>
        public int MaxDegreeOfParallelism { get; }

        public float[] Elevation { get; }
        public float[] Proximity { get; }
        public float[] Scratch { get; }
        public byte[] Temperature { get; }
        public byte[] Moisture { get; }
        public ushort[] ShoreDistance { get; }
        public ushort[] Slope { get; }
        public byte[] RiverFlow { get; }
        public byte[] Danger { get; }
        public bool[] Lake { get; }
    }
}
