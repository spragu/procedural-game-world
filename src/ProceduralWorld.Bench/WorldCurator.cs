using System.Globalization;
using System.Net;
using System.Text.Json;
using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Bench;

internal static class WorldCurator
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private sealed record Metrics(Dictionary<string, double> LandBiomes, double RouteLength, int Chokepoints,
        Dictionary<string, double> CoverByDanger, double LandingBalance, double? CrossingP90, double UnservedRiverShare,
        int Sites, int Regions);

    private sealed record Candidate(int Seed, string? Fingerprint, double? Score, Metrics? Metrics, string? Error);

    internal static int Run(string[] args, CancellationToken cancellationToken)
    {
        if (args.Length is < 3 or > 4)
            throw new ArgumentException("Use --curate <recipe.json> <output directory> [comma-separated seeds].");
        var recipe = WorldRecipe.Read(args[1]);
        if (recipe.Options.Gameplay is null)
            throw new InvalidDataException("The curator needs a recipe with a gameplay profile.");
        string output = Path.GetFullPath(args[2]);
        string portraits = Path.Combine(output, "thumbnails");
        Directory.CreateDirectory(portraits);
        var seeds = args.Length == 4 ? args[3].Split(',').Select(seed => int.Parse(seed, CultureInfo.InvariantCulture)) : Enumerable.Range(0, 10);
        var candidates = new List<Candidate>();
        foreach (int seed in seeds.Prepend(recipe.Options.Seed).Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var world = (recipe with { Options = recipe.Options with { Seed = seed } }).Generate(cancellationToken);
                var metrics = Measure(world, cancellationToken);
                double score = Rank(metrics, Math.Max(world.Map.Scale.Width, world.Map.Scale.Height));
                candidates.Add(new(seed, WorldFingerprint.Compute(world.Map, cancellationToken), score, metrics, null));
                SaveThumbnail(world, Path.Combine(portraits, Thumbnail(seed)));
                Console.WriteLine(FormattableString.Invariant($"Seed {seed} scored {score:F2}."));
            }
            catch (GameplayGenerationException exception)
            {
                candidates.Add(new(seed, null, null, null, exception.Message));
                Console.WriteLine(FormattableString.Invariant($"Seed {seed} rejected. {exception.Message}"));
            }
        }

        var ranked = candidates.OrderByDescending(candidate => candidate.Score).ThenBy(candidate => candidate.Seed).ToArray();
        var selectedSeeds = ranked.Where(candidate => candidate.Score.HasValue).Take(2).Select(candidate => candidate.Seed).ToArray();
        File.WriteAllText(Path.Combine(output, "ranking.json"), JsonSerializer.Serialize(new { recipe.Id, recipeSeed = recipe.Options.Seed,
            selectedSeeds, candidates = ranked }, Json));
        WriteContactSheet(Path.Combine(output, "contact-sheet.html"), recipe, ranked);
        return selectedSeeds.Length == 2 ? 0 : 1;
    }

    private static Metrics Measure(WorldGenerationResult world, CancellationToken token)
    {
        var map = world.Map;
        var gameplay = world.Gameplay!;
        var counts = new int[256];
        var terrainByTier = new int[6];
        var coverByTier = new int[6];
        for (int row = 0; row < map.Height; row++)
        {
            token.ThrowIfCancellationRequested();
            for (int column = 0; column < map.Width; column++)
            {
                var tile = map[column, row];
                if (Biomes.Get(tile.Biome).IsWater) continue;
                counts[(byte)tile.Biome]++;
                int tier = (int)DangerScale.ToTier(tile.Danger);
                terrainByTier[tier]++;
                if ((gameplay.CollisionAt(column, row) & WorldTileCollision.BlocksBullets) != 0) coverByTier[tier]++;
            }
        }
        int land = counts.Sum();
        var landBiomes = Enum.GetValues<BiomeId>().Where(biome => counts[(byte)biome] > 0)
            .ToDictionary(biome => biome.ToString(), biome => counts[(byte)biome] / (double)land);
        var cover = Enum.GetValues<DangerTier>().Where(tier => terrainByTier[(int)tier] > 0)
            .ToDictionary(tier => tier.ToString(), tier => coverByTier[(int)tier] / (double)terrainByTier[(int)tier]);
        int chokepoints = 0;
        bool previousNarrow = false;
        float narrowClearance = Math.Max(gameplay.Profile.ArenaExitWidth / 2, gameplay.Profile.MinimumRouteWidth / 2)
            + gameplay.Profile.PlayerRadius * 2;
        foreach (var tile in gameplay.Routes[0].Tiles)
        {
            bool narrow = gameplay.Traversal.ClearanceAt(tile.X, tile.Y) <= narrowClearance;
            if (narrow && !previousNarrow) chokepoints++;
            previousNarrow = narrow;
        }
        float longest = gameplay.Landings.Max(landing => landing.TravelSecondsToCore);
        double balance = longest > 0 ? gameplay.Landings.Min(landing => landing.TravelSecondsToCore) / longest : 0;
        var crossings = gameplay.Quality.CrossingSpacing!;
        return new Metrics(landBiomes, gameplay.Routes[0].Length, chokepoints, cover, balance,
            crossings.NinetiethPercentileDistance, crossings.ShareWithoutCrossing, gameplay.Sites.Count, gameplay.Regions.Regions.Count);
    }

    private static double Rank(Metrics metrics, float extent)
    {
        double biome = Math.Min(1, metrics.LandBiomes.Count(entry => entry.Value >= .005) / 12d);
        double idealRoute = 2350d * extent / 4096;
        double travel = Math.Min(metrics.RouteLength / idealRoute, idealRoute / metrics.RouteLength);
        double chokes = metrics.Chokepoints == 0 ? 0 : Math.Min(metrics.Chokepoints / 4d, 12d / metrics.Chokepoints);
        double cover = metrics.CoverByDanger.Count == 0 ? 0 : metrics.CoverByDanger.Values.Average(share => Math.Min(1, share / .007));
        double crossings = (1 - metrics.UnservedRiverShare) / Math.Max(1, (metrics.CrossingP90 ?? 0) / 75);
        return 100 * (.18 * biome + .18 * travel + .14 * Math.Min(1, chokes) + .18 * cover
            + .16 * metrics.LandingBalance + .16 * crossings);
    }

    private static string Thumbnail(int seed) => seed.ToString(CultureInfo.InvariantCulture) + ".bmp";

    private static void SaveThumbnail(WorldGenerationResult world, string path)
    {
        var region = RenderRegion.Overview(world.Map, 240);
        var rgba = WorldRenderer.RenderRgba(world.Map, new RenderOptions
        {
            Region = region, Gameplay = world.Gameplay, ShowDangerTint = false, ShowProgression = true,
        });
        using var writer = new BinaryWriter(File.Create(path));
        int width = region.PixelWidth;
        int height = region.PixelHeight;
        int rowSize = (width * 3 + 3) & ~3;
        writer.Write((ushort)0x4D42);
        writer.Write(54 + rowSize * height);
        writer.Write(0);
        writer.Write(54);
        writer.Write(40);
        writer.Write(width);
        writer.Write(-height);
        writer.Write((ushort)1);
        writer.Write((ushort)24);
        writer.Write(0);
        writer.Write(rowSize * height);
        for (int field = 0; field < 4; field++) writer.Write(0);
        var row = new byte[rowSize];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int index = (y * width + x) * 4;
                row[x * 3] = rgba[index + 2];
                row[x * 3 + 1] = rgba[index + 1];
                row[x * 3 + 2] = rgba[index];
            }
            writer.Write(row);
        }
    }

    private static void WriteContactSheet(string path, WorldRecipe recipe, IReadOnlyList<Candidate> ranked)
    {
        using var writer = File.CreateText(path);
        writer.WriteLine("""
            <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
            <title>World seed rankings</title>
            <style>
            body{margin:28px auto;max-width:1150px;padding:0 16px;font:16px system-ui;background:#142126;color:#e2ece6}
            main{display:grid;grid-template-columns:repeat(auto-fit,minmax(225px,1fr));gap:16px}
            article{background:#223237;border-radius:8px;padding:12px}h1,h2,p{margin:0 0 10px}h2{font-size:1.05rem}
            img{display:block;width:100%;margin-bottom:12px;border-radius:4px}a{color:#9de3cb}
            </style>
            """);
        writer.WriteLine($"<h1>{WebUtility.HtmlEncode(recipe.Id)}</h1><p><a href=\"ranking.json\">Scores and measurements</a></p><main>");
        for (int index = 0; index < ranked.Count; index++)
        {
            var candidate = ranked[index];
            string label = candidate.Seed == recipe.Options.Seed ? " · recipe seed" : string.Empty;
            writer.WriteLine(FormattableString.Invariant($"<article><h2>Seed {candidate.Seed}{label}</h2>"));
            if (candidate.Metrics is { } metrics)
            {
                writer.WriteLine($"<img src=\"thumbnails/{Thumbnail(candidate.Seed)}\" alt=\"Generated biome and route map\">");
                writer.WriteLine(FormattableString.Invariant($"<p>Rank {index + 1} · {candidate.Score:F1}/100</p>"));
                writer.WriteLine(FormattableString.Invariant($"<p>{metrics.Regions} regions · {metrics.Sites} sites · {metrics.RouteLength:F0} unit approach</p>"));
            }
            else
                writer.WriteLine($"<p>{WebUtility.HtmlEncode(candidate.Error)}</p>");
            writer.WriteLine("</article>");
        }
        writer.WriteLine("</main></html>");
    }
}
