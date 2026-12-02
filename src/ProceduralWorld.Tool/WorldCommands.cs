using System.Diagnostics;
using System.Globalization;
using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Tool;

internal static class WorldCommands
{
    internal static int QualitySweep(int seedCount, bool cliffPasses, WorldRecipe? recipe, CancellationToken cancellationToken)
    {
        const int minimumAcceptancePercent = 95;
        const int minimumLandmarks = 3;
        var profile = recipe is null ? new GameplayProfile() : recipe.Options.Gameplay ??
            throw new InvalidDataException("The quality sweep requires a recipe with gameplay enabled.");
        float requiredRouteClearance = Math.Max(profile.MinimumRouteWidth, profile.ArenaExitWidth) / 2f;
        float requiredArenaClearance = profile.ArenaCoverTemplate is null ? profile.ArenaRadius + profile.PlayerRadius : requiredRouteClearance;
        bool passed = true;
        var terraces = cliffPasses ? new CliffTerraces { OpenPasses = true } : null;
        var sweepOptions = recipe?.Options;
        Console.WriteLine(recipe is null
            ? $"Gameplay layout v{GameplayWorld.LayoutVersion}; terraces and passes {(cliffPasses ? "on" : "off")}; default profile at 512x320; seeds 0..{seedCount - 1}."
            : $"{recipe.LayoutArchetype} layout v{recipe.GameplayLayoutVersion}; {sweepOptions!.Width}x{sweepOptions.Height}; seeds 0..{seedCount - 1}.");
        Console.WriteLine("Rejected seeds are reported, never silently replaced. Connected share is measured over walkable land.");
        foreach (ContinentShape shape in sweepOptions is null ? Enum.GetValues<ContinentShape>() : [sweepOptions.Shape])
        {
            var accepted = new List<GameplayQualityReport>();
            var failures = new List<(int Seed, string Reason)>();
            for (int seed = 0; seed < seedCount; seed++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var result = recipe is null
                        ? WorldGenerator.GenerateDetailed(new() { Seed = seed, Shape = shape, Gameplay = profile, Terraces = terraces },
                            cancellationToken: cancellationToken)
                        : (recipe with { Options = sweepOptions! with { Seed = seed }, OriginalSource = null }).Generate(cancellationToken);
                    accepted.Add(result.Gameplay!.Quality);
                }
                catch (GameplayGenerationException exception)
                {
                    failures.Add((seed, exception.Message));
                }
            }
            Console.WriteLine($"{shape}: accepted {accepted.Count}/{seedCount} ({100.0 * accepted.Count / seedCount:F1}%); rejected {failures.Count}.");
            if (100 * accepted.Count < minimumAcceptancePercent * seedCount)
            {
                Console.Error.WriteLine($"  {shape} failed the {minimumAcceptancePercent}% seed acceptance threshold.");
                passed = false;
            }
            if (accepted.Count > 0)
            {
                float routeClearance = accepted.Min(report => report.MinimumRouteClearance);
                float arenaClearance = accepted.Min(report => report.ArenaClearance);
                int landmarks = accepted.Min(report => report.ProgressionLandmarks);
                int landings = accepted.Min(report => report.CoastalLandings);
                Console.WriteLine($"  Connected land median {Median(accepted.Select(report => 100.0 * report.PlayableTiles / report.WalkableTiles)):F1}%; " +
                    $"minimum route clearance {routeClearance:F1}; " +
                    $"minimum arena clearance {arenaClearance:F1}; " +
                    $"worlds with crossings {accepted.Count(report => report.CrossingCount > 0)}/{accepted.Count}; " +
                    $"median placement attempts {Median(accepted.Select(report => (double)report.PlacementAttempts)):F1}; " +
                    $"route repairs {accepted.Sum(report => report.RouteRepairCrossings)}; " +
                    $"minimum landmarks {landmarks}; " +
                    $"median endgame danger {Median(accepted.Select(report => (double)report.EndgameDanger)):F3}; " +
                    $"median/max center distance {Median(accepted.Select(report => (double)report.EndgameDistanceToCenter)):F1}/{accepted.Max(report => report.EndgameDistanceToCenter):F1}; " +
                    $"optional sites median/min {Median(accepted.Select(report => (double)report.OptionalSites)):F1}/{accepted.Min(report => report.OptionalSites)}; " +
                    $"events median {Median(accepted.Select(report => (double)report.PublicEventSites)):F1}; " +
                    $"entrances median {Median(accepted.Select(report => (double)report.DungeonEntrances)):F1}; " +
                    $"encounters median {Median(accepted.Select(report => (double)report.EncounterLocations)):F1}; " +
                    $"minimum landings {landings}, " +
                    $"minimum circuit {accepted.Min(report => report.RegionalLoopLength):F1} units, " +
                    $"maximum approach ratio {accepted.Max(report => report.ApproachTravelRatio):F2}.");
                var spacing = accepted.Select(report => report.CrossingSpacing).OfType<CrossingSpacingReport>().ToArray();
                int riverTiles = spacing.Sum(report => report.RiverTiles);
                if (riverTiles > 0)
                {
                    var withCrossings = spacing.Where(report => report.MedianDistance.HasValue).ToArray();
                    string distances = withCrossings.Length == 0 ? "no measured distances" :
                        $"median of world medians {Median(withCrossings.Select(report => (double)report.MedianDistance!.Value)):0.##}, " +
                        $"median of world p90s {Median(withCrossings.Select(report => (double)report.NinetiethPercentileDistance!.Value)):0.##}, " +
                        $"longest {withCrossings.Max(report => report.LongestDistance):0.##} units";
                    int withoutCrossing = spacing.Sum(report => report.RiverTilesWithoutCrossing);
                    Console.WriteLine($"  Crossing spacing: {distances}; {withoutCrossing / (double)riverTiles:P1} of river tiles without a crossing.");
                }
                if (!(routeClearance >= requiredRouteClearance && arenaClearance >= requiredArenaClearance &&
                      landmarks >= minimumLandmarks && landings >= profile.CoastalLandingCount))
                {
                    Console.Error.WriteLine($"  {shape} failed an accepted-world threshold. " +
                        $"Required minimums are {requiredRouteClearance:F2} units of route clearance, " +
                        $"{requiredArenaClearance:F2} units of arena clearance, {minimumLandmarks} landmarks, " +
                        $"and {profile.CoastalLandingCount} landings.");
                    passed = false;
                }
            }
            foreach (var failure in failures.Take(5)) Console.WriteLine($"  Rejected seed {failure.Seed}: {failure.Reason}");
            if (failures.Count > 5) Console.WriteLine($"  Additional rejected seeds: {string.Join(", ", failures.Skip(5).Select(failure => failure.Seed))}");
        }
        return passed ? 0 : 1;
    }

    static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2.0 : sorted[middle];
    }

    internal static int Generate(string[] args, bool export, CancellationToken cancellationToken)
    {
        int index = 1;
        string exportPath = export && index < args.Length && !args[index].StartsWith("--", StringComparison.Ordinal)
            ? args[index++]
            : "world.pworld";
        var flags = new HashSet<string>(StringComparer.Ordinal);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (; index < args.Length; index++)
        {
            string arg = args[index];
            if (arg is "--no-gameplay" or "--no-hydro" or "--name-geography" or "--timings" || export && arg == "--runtime")
            {
                if (!flags.Add(arg))
                    throw new ArgumentException($"Duplicate option {arg}.");
                continue;
            }
            bool known = arg is "--recipe" or "--seed" or "--size" or "--world-size" or "--tile-size" or "--shape" or "--phase" or "--dungeon" or "--seed-streams" or "--wind";
            known |= export && arg is "--schema" or "--chunk" or "--height-scale" or "--epoch-draft" or "--index" or "--parcels";
            if (!known || index + 1 == args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Unknown option or missing value: {arg}.");
            if (!values.TryAdd(arg, args[++index]))
                throw new ArgumentException($"Duplicate option {arg}.");
        }

        string? epochPath = values.GetValueOrDefault("--epoch-draft");
        string? indexPath = values.GetValueOrDefault("--index");
        if (export)
        {
            exportPath = Path.GetFullPath(exportPath);
            indexPath = Path.GetFullPath(indexPath ?? Path.Combine(Path.GetDirectoryName(exportPath)!, "world-index.json"));
            epochPath = epochPath is null ? null : Path.GetFullPath(epochPath);
            string[] destinations = epochPath is null ? [exportPath, indexPath, indexPath + ".lock"]
                : [exportPath, indexPath, indexPath + ".lock", epochPath];
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            if (destinations.Distinct(comparer).Count() != destinations.Length ||
                values.TryGetValue("--recipe", out string? input) && destinations.Contains(Path.GetFullPath(input), comparer))
                throw new ArgumentException("The world archive, index, recipe and epoch draft must use distinct files.");
        }

        int schema = ReadInt("--schema", WorldArchiveManifest.LegacySchemaVersion);
        if (flags.Contains("--runtime") && !values.ContainsKey("--schema")) schema = WorldArchiveManifest.CurrentSchemaVersion;
        if (schema is not (WorldArchiveManifest.LegacySchemaVersion or WorldArchiveManifest.CurrentSchemaVersion))
            throw new ArgumentException("--schema must be 1 or 2.");

        (int Target, int Minimum)? parcelAreas = null;
        if (values.TryGetValue("--parcels", out string? parcels))
        {
            string[] terms = parcels.Split('x', 'X');
            if (terms.Length != 2 || !int.TryParse(terms[0], CultureInfo.InvariantCulture, out int target) ||
                !int.TryParse(terms[1], CultureInfo.InvariantCulture, out int minimum))
                throw new ArgumentException("--parcels requires <target>x<minimum> areas in tiles.");
            parcelAreas = (target, minimum);
            if (!values.ContainsKey("--schema")) schema = WorldArchiveManifest.CurrentSchemaVersion;
            if (schema != WorldArchiveManifest.CurrentSchemaVersion || flags.Contains("--no-gameplay"))
                throw new ArgumentException("--parcels requires schema 2 and gameplay.");
        }

        int seed = ReadInt("--seed", 1337);
        int chunkSize = ReadInt("--chunk", 128);
        float heightScale = ReadFloat("--height-scale", "40");
        string[] rasterSize = values.GetValueOrDefault("--size", "512x320").Split('x', 'X');
        if (rasterSize.Length != 2 || !int.TryParse(rasterSize[0], CultureInfo.InvariantCulture, out int width) ||
            !int.TryParse(rasterSize[1], CultureInfo.InvariantCulture, out int height))
            throw new ArgumentException("--size requires two tile counts in WxH format.");

        WorldSize? worldSize = null;
        if (values.ContainsKey("--world-size") || values.ContainsKey("--tile-size"))
        {
            if (values.ContainsKey("--size") || !values.TryGetValue("--world-size", out string? size) ||
                !values.ContainsKey("--tile-size"))
                throw new ArgumentException("Use --world-size <WxH> with --tile-size <units>. Use --size separately for legacy raster sizes.");

            var parts = size.Split('x', 'X');
            if (parts.Length != 2 || !float.TryParse(parts[0], CultureInfo.InvariantCulture, out float worldWidth) ||
                !float.TryParse(parts[1], CultureInfo.InvariantCulture, out float worldHeight))
                throw new ArgumentException("--world-size requires two numbers in WxH format.");
            worldSize = new WorldSize(worldWidth, worldHeight, ReadFloat("--tile-size", "2"));
        }

        if (!Enum.TryParse<ContinentShape>(values.GetValueOrDefault("--shape", nameof(ContinentShape.Continent)), true, out var shape) ||
            !Enum.IsDefined(shape))
            throw new ArgumentException($"--shape must be one of {string.Join(", ", Enum.GetNames<ContinentShape>())}.");

        var recipe = values.TryGetValue("--recipe", out string? recipePath) ? WorldRecipe.Read(recipePath) : null;
        if (recipe is not null && (flags.Any(flag => flag is "--no-gameplay" or "--no-hydro") ||
            values.Keys.Any(key => key is "--seed" or "--size" or "--world-size" or "--tile-size" or "--shape" or "--dungeon")))
            throw new ArgumentException("Use --recipe <file> without individual world generation options.");

        var options = recipe?.Options ?? new WorldGenerationOptions
        {
            Seed = seed,
            Width = width,
            Height = height,
            Size = worldSize,
            Shape = shape,
            RiverCount = flags.Contains("--no-hydro") ? 0 : 42,
            Gameplay = flags.Contains("--no-gameplay") ? null : new GameplayProfile(),
        };
        if (values.TryGetValue("--dungeon", out string? dungeon))
        {
            if (!Enum.TryParse<DungeonLayout>(dungeon, ignoreCase: true, out var layout) || !Enum.IsDefined(layout) ||
                flags.Contains("--no-gameplay") || values.ContainsKey("--shape"))
                throw new ArgumentException("Select --dungeon rooms or --dungeon cave for a gameplay instance.");
            var dungeonSize = worldSize ?? (values.ContainsKey("--size") ? new WorldSize(width * 2f, height * 2f, 2f) : null);
            recipe = WorldRecipe.CreateDungeon(FormattableString.Invariant($"dungeon-{seed}"), seed, layout, dungeonSize);
            options = recipe.Options;
        }
        if (values.TryGetValue("--seed-streams", out string? streams))
        {
            options = options with
            {
                SeedStreams = streams switch
                {
                    "legacy" => SeedStreamVersion.LegacyOffsets,
                    "named" => SeedStreamVersion.NamedV1,
                    _ => throw new ArgumentException("--seed-streams requires legacy or named."),
                },
            };
            if (recipe is not null) recipe = recipe.WithOptions(options);
        }
        if (values.TryGetValue("--wind", out string? wind))
        {
            options = options with
            {
                PrevailingWind = wind switch
                {
                    "west-to-east" => WindDirection.WestToEast,
                    "east-to-west" => WindDirection.EastToWest,
                    "north-to-south" => WindDirection.NorthToSouth,
                    "south-to-north" => WindDirection.SouthToNorth,
                    _ => throw new ArgumentException("--wind requires west-to-east, east-to-west, north-to-south or south-to-north."),
                },
            };
            if (recipe is not null) recipe = recipe.WithOptions(options);
        }
        if (recipe?.Dungeon is not null && !values.ContainsKey("--schema"))
            schema = WorldArchiveManifest.CurrentSchemaVersion;
        if (values.ContainsKey("--phase") || flags.Contains("--name-geography"))
        {
            recipe ??= WorldRecipe.Create(FormattableString.Invariant($"seed-{seed}"), options);
            recipe = recipe with
            {
                Phase = ReadInt("--phase", recipe.Phase),
                NameGeography = recipe.NameGeography || flags.Contains("--name-geography"),
            };
        }

        Console.WriteLine($"Generating world (seed {options.Seed}, {options.Shape}, {options.Width}x{options.Height} tiles)...");
        var stopwatch = Stopwatch.StartNew();
        var result = recipe is null
            ? WorldGenerator.GenerateDetailed(options, cancellationToken: cancellationToken)
            : recipe.Generate(cancellationToken);
        stopwatch.Stop();
        Console.WriteLine($"Generation finished in {stopwatch.ElapsedMilliseconds} ms.");

        if (flags.Contains("--timings"))
        {
            foreach (var timing in result.Timings) Console.WriteLine($"{timing.Pass,-37} {timing.Milliseconds,9} ms");
            foreach (var stage in result.GameplayConstructionTimings)
                Console.WriteLine($"  {stage.Stage,-35} {stage.Milliseconds,9:F2} ms ({stage.Calls} calls)");
        }

        if (!export)
        {
            Console.WriteLine($"Fingerprint: {WorldFingerprint.Compute(result.Map, cancellationToken)}");
            if (result.Gameplay is { } gameplay)
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(gameplay.Quality, CliJson.Options));
            return 0;
        }

        Console.WriteLine($"Writing archive to '{exportPath}' (chunk size {chunkSize}, height scale {heightScale})...");
        var exportOptions = new WorldArchiveExportOptions
        {
            SchemaVersion = schema,
            ChunkSize = chunkSize,
            HeightScale = heightScale,
            IncludeGameplay = result.Gameplay is not null,
            IncludeHydrology = result.Hydrology is not null,
            ParcelAreas = parcelAreas,
            RuntimeOnly = flags.Contains("--runtime"),
        };

        return Export(result, recipe, recipePath, exportPath, indexPath!, epochPath, exportOptions, cancellationToken);

        int ReadInt(string name, int fallback)
        {
            if (!values.TryGetValue(name, out string? value))
                return fallback;
            if (!int.TryParse(value, CultureInfo.InvariantCulture, out int number))
                throw new ArgumentException($"{name} requires an integer.");
            return number;
        }

        float ReadFloat(string name, string fallback)
        {
            if (!float.TryParse(values.GetValueOrDefault(name, fallback), CultureInfo.InvariantCulture, out float number) ||
                !float.IsFinite(number))
                throw new ArgumentException($"{name} requires a finite number.");
            return number;
        }
    }

    private static int Export(WorldGenerationResult result, WorldRecipe? recipe, string? recipePath, string exportPath,
        string indexPath, string? epochPath, WorldArchiveExportOptions options, CancellationToken token)
    {
        string pending = exportPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WorldArchiveWriter.WriteToFile(result, pending, options, token);
            var package = WorldArchiveReader.ReadFromFile(pending, cancellationToken: token);
            if (!package.VerifyIntegrity(out string? error))
                throw new InvalidDataException($"Verification failed: {error}");

            WorldEpochDraft? draft = null;
            if (epochPath is not null && !options.RuntimeOnly)
                draft = WorldEpochDraft.ReadArchive(pending, token);
            else if (epochPath is not null)
            {
                using var input = File.OpenRead(pending);
                if (input.Length > 64 * 1024 * 1024) throw new InvalidDataException("The archive exceeds the registry size limit.");
                string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(input));
                draft = WorldEpochDraft.FromWorld(hash, result.Map, result.Gameplay, package.ParcelPlan, token);
            }
            recipe ??= WorldRecipe.Create(FormattableString.Invariant($"seed-{result.Map.Options.Seed}"), result.Map.Options);
            var worldIndex = new WorldIndex(indexPath);
            worldIndex.Install(pending, exportPath, package, recipe, recipePath, token);
            var fileInfo = new FileInfo(exportPath);
            Console.WriteLine($"Archive written successfully: {fileInfo.Length / 1024.0:F1} KB ({fileInfo.FullName})");
            Console.WriteLine("Verification: PASS");
            Console.WriteLine($"Fingerprint: {package.Manifest.Fingerprint}");
            Console.WriteLine($"ContentHash: {package.Manifest.ContentHash}");
            Console.WriteLine($"Chunks: {package.Manifest.Chunks.Count} ({package.Manifest.Dimensions.ChunksX}x{package.Manifest.Dimensions.ChunksY})");
            Console.WriteLine($"World index: {indexPath}");
            if (draft is not null)
            {
                draft.Write(epochPath!);
                Console.WriteLine($"Epoch draft written with {draft.Landings.Count} landings and {draft.Bosses.Count} required bosses.");
            }
            return 0;
        }
        finally
        {
            File.Delete(pending);
        }
    }
}
