// Runs the game's own map readers, landing rule and parcel preparation on generated archives.
// Read-only: it references an existing development build of the game and reads archives from a scratch folder.
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using BulletHellBackend.Contracts.Content;
using BulletHellCore.Game.World.Tile;
using BulletHellServer;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

int registryPass = 0, registryTried = 0, landingPass = 0, landingTried = 0;
foreach (string path in args.SelectMany(argument => Directory.Exists(argument) ? Directory.GetFiles(argument, "*.pworld").OrderBy(name => name, StringComparer.Ordinal) : new[] { argument }.AsEnumerable()))
{
    var bytes = File.ReadAllBytes(path);
    string sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    Console.WriteLine($"{Path.GetFileName(path)}: {bytes.Length:N0} bytes");

    TileWorld? registryWorld = null, fixedWorld = null;
    try { registryWorld = WorldMapValidation.Read(bytes); }
    catch (Exception exception) { Console.WriteLine($"  registry reader (WorldMapValidation.Read): rejected - {exception.Message}"); }
    try { fixedWorld = WorldMapValidation.ReadFixedOutworld(bytes); }
    catch (Exception exception) { Console.WriteLine($"  fixed-outworld reader (ReadFixedOutworld): rejected - {exception.Message}"); }
    var world = registryWorld ?? fixedWorld;
    if (world is null) continue;
    Console.WriteLine($"  loaded {world.Width}x{world.Height} at {world.TileSize} units per tile; registry reader {(registryWorld is null ? "rejected" : "accepted")}, fixed-outworld reader {(fixedWorld is null ? "rejected" : "accepted")}");

    long land = 0, water = 0, obstacle = 0;
    foreach (var tile in world.Tiles)
    {
        if (tile is null) continue;
        if (tile.IsWater) water++;
        else if (tile.IsObstacle) obstacle++;
        else land++;
    }
    Console.WriteLine($"  tiles: land {land} ({100.0 * land / world.Tiles.Length:0.0}%), water {water}, obstacle {obstacle}");

    // The registry's landing rule: every landing fits the player body on safe non-water terrain, and all connect.
    var landings = world.SpawnPoints.Distinct().ToList();
    var tiers = landings.Select(point => world.GetTile(point.X, point.Y)).Select(tile => tile is null ? "none" : $"{tile.DangerTier}{(tile.IsWater ? "/water" : "")}").ToList();
    landingTried++;
    try
    {
        WorldMapValidation.RequirePlacements(world, new OutworldEpoch { Landings = landings.Select(point => new WorldTilePoint { X = point.X, Y = point.Y }).ToList() });
        landingPass++;
        Console.WriteLine($"  registry landing rule on the archive's {landings.Count} spawn points: pass ({string.Join(", ", tiers)})");
    }
    catch (InvalidDataException exception)
    {
        Console.WriteLine($"  registry landing rule on the archive's {landings.Count} spawn points: FAIL - {exception.Message} ({string.Join(", ", tiers)})");
    }

    // Registry parcel preparation (geometry version 1) and its acceptance rule: every plot connected and large enough.
    foreach (var (target, minimum) in new[] { (1125, 320), (977, 200), (4096, 320) })
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var geometry = WorldMapValidation.Build(world, sha, 1, target, minimum);
            int fragmented = geometry.Plots.Count(plot => plot.Fragments != 1), small = geometry.Plots.Count(plot => plot.Area < minimum);
            int bad = geometry.Plots.Count(plot => plot.Fragments != 1 || plot.Area < minimum);
            long assigned = geometry.TilePlots.LongCount(plot => plot >= 0);
            bool pass = bad == 0;
            if (target == 1125) { registryTried++; if (pass) registryPass++; }
            Console.WriteLine($"  registry parcels v1, target {target} min {minimum}: {geometry.Plots.Count} plots, {fragmented} disconnected, {small} under minimum -> " +
                $"{(pass ? "accepted" : "REJECTED by RequireGeometry")}; {100.0 * assigned / Math.Max(1, land):0.0}% of land assigned; {clock.ElapsedMilliseconds} ms");
        }
        catch (InvalidDataException exception)
        {
            if (target == 1125) registryTried++;
            Console.WriteLine($"  registry parcels v1, target {target} min {minimum}: refused - {exception.Message}");
        }
    }

    // Fixed-outworld parcel preparation (geometry version 3), which splits and absorbs fragments.
    foreach (var (target, minimum) in new[] { (1125, 320), (977, 200), (4096, 320) })
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var geometry = FixedOutworldGeometry.Build(world, sha, 1, target, minimum);
            FixedOutworldGeometry.Validate(geometry, world, sha, 1, target, minimum);
            var areas = geometry.Plots.Select(plot => plot.Area).OrderBy(area => area).ToList();
            double unitArea = world.TileSize * world.TileSize;
            Console.WriteLine($"  fixed parcels v3, target {target} min {minimum}: {geometry.Plots.Count} plots, all connected; area min {areas[0]}, median {areas[areas.Count / 2]}, max {areas[^1]} tiles " +
                $"(median {areas[areas.Count / 2] * unitArea:0} square units); {clock.ElapsedMilliseconds} ms");
        }
        catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException)
        {
            Console.WriteLine($"  fixed parcels v3, target {target} min {minimum}: refused - {exception.Message}");
        }
    }
}
Console.WriteLine($"Summary: registry parcel rule (target 1125, min 320) accepted {registryPass} of {registryTried} worlds; registry landing rule passed {landingPass} of {landingTried}.");
