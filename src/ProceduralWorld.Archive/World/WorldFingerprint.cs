using System.Security.Cryptography;
using System.Text;
using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.World;

public static class WorldFingerprint
{
    internal const int LegacyFormatVersion = 4;
    internal const int LegacyGameplayLayoutVersion = 6;
    internal const int PhysicalScaleFormatVersion = 5;
    public const int FormatVersion = PhysicalScaleFormatVersion;

    public static string Compute(WorldMap map, CancellationToken cancellationToken = default)
    {
        if (map is null) throw new ArgumentNullException(nameof(map));
        return ComputeForFormat(map, map.FingerprintFormatVersion, cancellationToken);
    }

    internal static bool SupportsFormat(int formatVersion) => formatVersion is LegacyFormatVersion or PhysicalScaleFormatVersion;

    internal static string ComputeForFormat(WorldMap map, int formatVersion, CancellationToken cancellationToken = default) =>
        ComputeFingerprint(map, formatVersion, cancellationToken, runtimeOnly: false);

    internal static string ComputeRuntime(WorldMap map, CancellationToken cancellationToken) =>
        ComputeFingerprint(map, map.FingerprintFormatVersion, cancellationToken, runtimeOnly: true);

    private static string ComputeFingerprint(WorldMap map, int formatVersion, CancellationToken cancellationToken, bool runtimeOnly)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!SupportsFormat(formatVersion))
            throw new NotSupportedException($"Unsupported world fingerprint format {formatVersion}.");

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var header = new MemoryStream();
        using (var writer = new BinaryWriter(header, Encoding.UTF8, leaveOpen: true))
        {
            var options = map.Options;
            writer.Write("ProceduralWorld");
            writer.Write(formatVersion);
            writer.Write(map.GeneratorVersion);
            writer.Write(options.Seed);
            if (options.SeedStreams != SeedStreamVersion.LegacyOffsets)
            {
                writer.Write("seed streams");
                writer.Write((int)options.SeedStreams);
            }
            if (options.PrevailingWind != WindDirection.WestToEast)
            {
                writer.Write("prevailing wind");
                writer.Write((int)options.PrevailingWind);
            }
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
            if (formatVersion == PhysicalScaleFormatVersion)
            {
                writer.Write(map.Scale.TileSize);
                writer.Write(map.Scale.Width);
                writer.Write(map.Scale.Height);
                writer.Write(options.Size.HasValue);
                if (options.Size is { } size)
                {
                    writer.Write(size.Width);
                    writer.Write(size.Height);
                    writer.Write(size.TileSize);
                }
            }
            writer.Write(options.Gameplay is not null);
            if (options.Gameplay is { } gameplay)
            {
                writer.Write(map.GameplayLayoutVersion);
                writer.Write(gameplay.WorldExtent);
                writer.Write(gameplay.PlayerRadius);
                writer.Write(gameplay.MovementSpeed);
                writer.Write(gameplay.MinimumRouteWidth);
                writer.Write(gameplay.ArenaRadius);
                writer.Write(gameplay.ArenaExitWidth);
                writer.Write(gameplay.MinimumLandmarkDistance);
                writer.Write(gameplay.MaximumStarterDanger);
                writer.Write(gameplay.RegionCount);
                writer.Write(gameplay.SitesPerRegion);
                writer.Write(gameplay.MinimumSiteSpacing);
                writer.Write(gameplay.CoastalLandingCount);
                if (gameplay.ContentDensity is { } density)
                {
                    writer.Write(density.AreaPerRegion);
                    writer.Write(density.PlayableAreaPerSite);
                    writer.Write(density.AreaPerLandmark);
                    writer.Write(density.AreaPerLanding);
                    if (density.SiteDensityVariation is { } variation) writer.Write(variation);
                }
                if (gameplay.UseCatalogueThemes) writer.Write("catalogue region themes");
                if (gameplay.TerrainAwareRoads) writer.Write("terrain-aware roads");
                if (gameplay.UseRoadHierarchy) writer.Write("road hierarchy");
                if (gameplay.UseCoarseRoadSearch) writer.Write("coarse road search");
                if (gameplay.UseBiomeProvinces) writer.Write("biome provinces and enclaves");
                if (gameplay.FollowTerrainRegions) writer.Write("terrain region growth");
                if (gameplay.UseAuthoredTemplates) writer.Write("authored gameplay templates");
                if (gameplay.ArenaCoverTemplate is { } arena)
                {
                    writer.Write("arena cover template");
                    writer.Write(arena);
                }
                if (gameplay.ExtraObstacles != WorldObstacleLayers.None)
                {
                    writer.Write("extra obstacle layers");
                    writer.Write((byte)gameplay.ExtraObstacles);
                }
            }
            if (options.Terraces is { } terraces)
            {
                writer.Write("cliff terraces");
                writer.Write(terraces.ElevationScale);
                writer.Write(terraces.StepHeight);
                writer.Write(terraces.BlockingGrade);
                if (terraces.OpenPasses) writer.Write("open passes");
            }
            if (options.DangerSources is { } sources)
            {
                writer.Write("danger sources");
                writer.Write(sources.Count);
                foreach (var source in sources)
                {
                    writer.Write(source.Falloff ?? 0f);
                    writer.Write(source.Strength);
                    writer.Write(source.Points.Count);
                    foreach (var point in source.Points)
                    {
                        writer.Write(point.X);
                        writer.Write(point.Y);
                    }
                }
            }
            if (options.TerrainLayout is { } layout)
            {
                writer.Write("terrain layout");
                writer.Write((byte)layout);
            }
            if (options.UseCoarseSimulation) writer.Write("four-unit world simulation");
            if (options.UseFordsAndWaterfalls) writer.Write("fords and waterfalls");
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
            {
                var tile = tiles[start + offset];
                if (runtimeOnly) tile = tile.ForRuntime();
                tile.WriteCanonical(buffer.Slice(offset * WorldTile.CanonicalSize, WorldTile.CanonicalSize));
            }

            hash.AppendData(buffer[..(count * WorldTile.CanonicalSize)]);
        }

        return WorldArchiveHash.Hex(hash.GetHashAndReset());
    }
}
