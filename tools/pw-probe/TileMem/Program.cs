// Measures what the game's tile model costs per tile, using the game's own BulletHellCore assembly (read-only reference).
using System.Diagnostics;
using BulletHellCore.Game.World.Tile;
using BulletHellCore.Net.NetData;

const int Size = 1024;
GC.Collect();
GC.WaitForPendingFinalizers();
GC.Collect();
long before = GC.GetTotalMemory(forceFullCollection: true);
var clock = Stopwatch.StartNew();
var world = new TileWorld(Size, Size, 0.5f);
clock.Stop();
long after = GC.GetTotalMemory(forceFullCollection: true);
double perTile = (after - before) / (double)(Size * Size);
Console.WriteLine($"TileWorld {Size}x{Size}: {(after - before) / (1024.0 * 1024.0):0.0} MiB managed, {perTile:0.0} bytes per tile, built in {clock.ElapsedMilliseconds} ms");
foreach (int edge in new[] { 512, 1024, 2048, 4096 })
    Console.WriteLine($"  {edge}x{edge} tiles -> {perTile * edge * edge / (1024.0 * 1024.0):0} MiB per loaded world");

using var stream = new MemoryStream();
using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
    NetTile.FromTile(world.Tiles[0]).WriteNetData(writer);
Console.WriteLine($"NetTile wire size: {stream.Length} bytes per tile");
GC.KeepAlive(world);

// What would world-unit sight limits cost on the shipped 0.5-unit outworld? Uses the game's own reader and field of view.
if (args.Length > 0 && args[0] == "fov")
{
    const string Archive = @"C:\Users\spagu\dev\BulletHell\BulletHellGame\BulletHellGame\GameData\Worlds\elderglen-expanse-landmark-pads.pworld";
    var outworld = PworldArchiveReader.ReadFromFile(Archive);
    Console.WriteLine($"Loaded {outworld.Width}x{outworld.Height} at {outworld.TileSize} units per tile; {outworld.SpawnPoints.Count} spawn points");
    var eyes = outworld.SpawnPoints.Select(point => (X: point.X + 0.5, Y: point.Y + 0.5)).ToList();
    // Add inland positions so the sample is not only coastal: step from each landing toward the map centre.
    foreach (var point in outworld.SpawnPoints.ToArray())
        for (int step = 1; step <= 3; step++)
        {
            int x = point.X + (outworld.Width / 2 - point.X) * step / 4, y = point.Y + (outworld.Height / 2 - point.Y) * step / 4;
            if (outworld.GetTile(x, y) is { IsWater: false, IsObstacle: false }) eyes.Add((x + 0.5, y + 0.5));
        }
    BulletHellCore.Game.World.Visibility.FieldOfView.ComputeVisibleTiles(outworld, eyes[0].X, eyes[0].Y, 20);
    foreach (int radius in new[] { 20, 40, 80 })
    {
        var times = new List<double>();
        var counts = new List<int>();
        foreach (var eye in eyes)
            for (int repeat = 0; repeat < 3; repeat++)
            {
                var timer = Stopwatch.StartNew();
                var visible = BulletHellCore.Game.World.Visibility.FieldOfView.ComputeVisibleTiles(outworld, eye.X, eye.Y, radius);
                times.Add(timer.Elapsed.TotalMilliseconds);
                counts.Add(visible.Count);
            }
        times.Sort();
        counts.Sort();
        int median = counts[counts.Count / 2];
        Console.WriteLine($"  radius {radius,3} tiles = {radius * outworld.TileSize,4} units: median {times[times.Count / 2],7:0.00} ms, worst {times[^1],7:0.00} ms per field-of-view pass " +
            $"({eyes.Count} eyes x 3); median {median} visible tiles = {median * 22 / 1000.0:0.0} kB as NetTiles");
    }
    // Walking at 10 units/s: new tiles per second is roughly the reveal diameter in tiles times tiles crossed per second.
    foreach (int radius in new[] { 20, 80 })
    {
        double perSecond = 2.0 * radius * (10.0 / outworld.TileSize);
        Console.WriteLine($"  walking at 10 units/s with radius {radius}: about {perSecond:0} new tiles/s = {perSecond * 22 / 1000.0:0.0} kB/s");
    }
}
