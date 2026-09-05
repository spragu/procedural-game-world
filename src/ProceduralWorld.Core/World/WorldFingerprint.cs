using System.Security.Cryptography;
using System.Text;

namespace ProceduralWorld.Core.World;

public static class WorldFingerprint
{
    public const int FormatVersion = 1;

    public static string Compute(WorldMap map, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(map);
        cancellationToken.ThrowIfCancellationRequested();

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var header = new MemoryStream();
        using (var writer = new BinaryWriter(header, Encoding.UTF8, leaveOpen: true))
        {
            var options = map.Options;
            writer.Write("ProceduralWorld");
            writer.Write(FormatVersion);
            writer.Write(map.GeneratorVersion);
            writer.Write(options.Seed);
            writer.Write(options.Width);
            writer.Write(options.Height);
            writer.Write((int)options.Shape);
            writer.Write(options.OceanRim);
            writer.Write(options.SeaLevel);
            writer.Write(options.TerrainScale);
            writer.Write(options.CoastWarp);
            writer.Write(options.MountainStrength);
            writer.Write(options.LatitudeStrength);
            writer.Write(options.TemperatureBias);
            writer.Write(options.MoistureBias);
            writer.Write(options.RiverCount);
            writer.Write(options.TransitionSoftness);
            writer.Write(options.DifficultyStrength);
            writer.Write(options.DifficultyCurve);
            writer.Write(options.DifficultyWarp);
        }

        hash.AppendData(header.GetBuffer().AsSpan(0, (int)header.Length));

        const int TilesPerBlock = 256;
        Span<byte> buffer = stackalloc byte[TilesPerBlock * WorldTile.CanonicalSize];
        var tiles = map.Tiles;
        for (int start = 0; start < tiles.Length; start += TilesPerBlock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(TilesPerBlock, tiles.Length - start);
            for (int offset = 0; offset < count; offset++)
                tiles[start + offset].WriteCanonical(buffer.Slice(offset * WorldTile.CanonicalSize, WorldTile.CanonicalSize));

            hash.AppendData(buffer[..(count * WorldTile.CanonicalSize)]);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }
}