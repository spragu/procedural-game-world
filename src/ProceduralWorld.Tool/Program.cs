using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;
using ProceduralWorld.Tool;

const string usage = """
    Usage: ProceduralWorld.Tool <command> [options]

    generate [world options]                      Generate a world and print its fingerprint and quality.
    export [output.pworld] [world options]        Generate and verify a world archive (default: world.pworld).
          --schema 1|2 (default: 1), --chunk <tiles>, --height-scale <units>, --runtime, --parcels <target>x<minimum>, --epoch-draft <file>, --index <file>
    validate <world.pworld>                       Verify archive checksums and decoded content.
    inspect <world.pworld> [--canonical-sha256]   Print the verified manifest or its canonical input SHA-256.
    render <world.pworld> <output.bmp> [view]      Draw an overview (default view: Biome).
    diff <before.pworld> <after.pworld> [--heatmap <output.bmp>]
    sweep [--recipe <file>] [--quick] [--cliff-passes]
    sweep --archive <world.pworld>                Measure archived river crossing spacing.
    curate <recipe.json> <directory> [seed,seed]  Rank candidate seeds and render a contact sheet.
    repack <source.pworld> <output.pworld> <entry-name> <payload-file>

    World options: --recipe <file> or --seed <int>, --shape <shape>, --size <WxH tiles>,
                   --world-size <WxH units> --tile-size <units>, --no-gameplay, --no-hydro
    --phase <0–8> selects the blight phase for a generated or exported world.
    --name-geography names regions, headwaters and peaks.
    --wind west-to-east|east-to-west|north-to-south|south-to-north sets prevailing wind.
    --seed-streams legacy|named selects the version of per-field seeds.
    --timings prints generation passes and gameplay construction stages.
    --dungeon rooms|cave generates a compact, enclosed instance.
    """;

if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine(usage);
    return 0;
}
if (args.Length == 0)
{
    Console.Error.WriteLine(usage);
    return 2;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};
var token = cancellation.Token;

try
{
    switch (args)
    {
        case ["generate", ..]:
            return WorldCommands.Generate(args, export: false, token);
        case ["export", ..]:
            return WorldCommands.Generate(args, export: true, token);
        case ["validate", var input]:
            var manifest = Open(input, token).Manifest;
            Console.WriteLine($"Verification: PASS ({manifest.ContentHash})");
            return 0;
        case ["inspect", var input]:
            Console.WriteLine(JsonSerializer.Serialize(Open(input, token).Manifest, CliJson.Options));
            return 0;
        case ["inspect", var input, "--canonical-sha256"]:
            Open(input, token);
            using (var stream = File.OpenRead(input))
            using (var canonicalZip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var entry = canonicalZip.GetEntry("manifest.json")!;
                Console.WriteLine(Convert.ToHexString(SHA256.HashData(WorldArchiveDataReader.ReadCanonicalSchemaTwoManifest(entry))));
            }
            return 0;
        case ["render", var input, var image, ..] when args.Length <= 4:
            Render(input, image, args.Length == 4 ? args[3] : nameof(MapView.Biome), token);
            return 0;
        case ["diff", var before, var after, ..] when args.Length == 3 || args is [_, _, _, "--heatmap", _]:
            ArchiveDiff.Run(before, after, args.Length == 5 ? args[4] : null, token);
            return 0;
        case ["sweep", "--archive", var input]:
            var archive = Open(input, token);
            var spacing = archive.Gameplay?.Quality.CrossingSpacing ??
                CrossingSpacingReport.Measure(archive.Map, archive.Manifest.Dimensions.TileSize, token);
            string distances = spacing.MedianDistance is { } median
                ? $"median {median:0.##}, p90 {spacing.NinetiethPercentileDistance:0.##}, longest {spacing.LongestDistance:0.##} units"
                : "no measured distances";
            Console.WriteLine($"Crossing spacing: {distances}; {spacing.RiverTilesWithoutCrossing}/{spacing.RiverTiles} river tiles without a crossing ({spacing.ShareWithoutCrossing:P1}).");
            return 0;
        case ["sweep", ..]:
            var options = args.Skip(1).ToList();
            int recipeIndex = options.IndexOf("--recipe");
            WorldRecipe? recipe = null;
            if (recipeIndex >= 0 && recipeIndex < options.Count - 1)
            {
                recipe = WorldRecipe.Read(options[recipeIndex + 1]);
                options.RemoveRange(recipeIndex, 2);
            }
            if (options.Any(option => option is not ("--quick" or "--cliff-passes")) ||
                (recipe is not null && options.Contains("--cliff-passes")))
                break;
            return WorldCommands.QualitySweep(options.Contains("--quick") ? 10 : 100,
                options.Contains("--cliff-passes"), recipe, token);
        case ["curate", ..]:
            return WorldCurator.Run(args, token);
        case ["repack", var source, var output, var entry, var payload]:
            WorldArchiveRepacker.Repack(source, output, entry, payload);
            Console.WriteLine(Path.GetFullPath(output));
            return 0;
    }
    Console.Error.WriteLine(usage);
    return 2;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("Cancelled.");
    return 130;
}
catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
    ArgumentException or FormatException or OverflowException or JsonException or NotSupportedException or GameplayGenerationException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static WorldArchivePackage Open(string input, CancellationToken token)
{
    var archive = WorldArchiveReader.ReadFromFile(input, cancellationToken: token);
    if (!archive.VerifyIntegrity(out string? error))
        throw new InvalidDataException(error);
    return archive;
}

static void Render(string input, string output, string viewName, CancellationToken token)
{
    if (!Enum.TryParse<MapView>(viewName, ignoreCase: true, out var view) || !Enum.IsDefined(view))
        throw new ArgumentException($"View must be one of {string.Join(", ", Enum.GetNames<MapView>())}.");
    if (Path.GetFullPath(input).Equals(Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("The input archive and output image must use distinct files.");
    var archive = Open(input, token);
    if (WorldRenderer.RequiresGameplay(view) && archive.Gameplay is null)
        throw new InvalidDataException($"The {view} view needs an archive with gameplay.");
    var region = RenderRegion.Overview(archive.Map);
    var pixels = WorldRenderer.RenderRgba(archive.Map, new RenderOptions
    {
        View = view, Region = region, Gameplay = archive.Gameplay, Hydrology = archive.Hydrology,
    });
    WorldImage.WriteBitmap(output, region.PixelWidth, region.PixelHeight, pixels);
    Console.WriteLine(Path.GetFullPath(output));
}

internal static class CliJson
{
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}
