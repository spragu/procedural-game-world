using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Archive;

public sealed record WorldEpochBossDraft(string Id, string EnemyId, int X, int Y, BiomeId Biome, DangerTier Danger, int Level);

/// <summary>Proposed registry terms bound to the exact exported archive.</summary>
public sealed record WorldEpochDraft(string MapSha256, int GeometryVersion, int GeometrySeed,
    double TargetPlotAreaWorldUnitsSquared, double MinimumPlotAreaWorldUnitsSquared, string SpawnProfile, string CastleProfile,
    IReadOnlyList<TilePosition> Landings, IReadOnlyList<WorldEpochBossDraft> Bosses)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static WorldEpochDraft ReadArchive(string path, CancellationToken cancellationToken = default)
    {
        using var source = File.OpenRead(path);
        if (source.Length is < 1 or > 64 * 1024 * 1024)
            throw new InvalidDataException("A registry epoch draft requires an archive within the registry size limit.");
        string hash = Convert.ToHexStringLower(SHA256.HashData(source));
        source.Position = 0;
        var archive = WorldArchiveReader.Read(source, new WorldArchiveReadOptions { MaxTotalUncompressedBytes = 128 * 1024 * 1024 },
            cancellationToken);
        if (!archive.VerifyIntegrity(out string? error))
            throw new InvalidDataException(error);
        return FromWorld(hash, archive.Map, archive.Gameplay, archive.ParcelPlan, cancellationToken);
    }

    public static WorldEpochDraft FromWorld(string hash, WorldMap map, GameplayWorld? gameplay, WorldParcelPlan? plan,
        CancellationToken cancellationToken)
    {
        if (map.Width > 2048 || map.Height > 2048 || map.Scale.TileSize is < 1.5f or > 8f || gameplay is null)
            throw new InvalidDataException("An epoch draft requires a registry-sized archive with gameplay metadata.");
        var landings = gameplay.Landings.Select(landing => landing.Center).Distinct()
            .Where(position => Clear(position) && !map[position.X, position.Y].IsWater &&
                DangerScale.ToTier(map[position.X, position.Y].Danger) == DangerTier.Safe).Take(32).ToArray();
        if (landings.Length == 0)
            throw new InvalidDataException("The archive has no safe clear landing in its playable area.");

        var bosses = new List<WorldEpochBossDraft>();
        var occupied = new HashSet<TilePosition>();
        foreach (var landmark in gameplay.Landmarks.OrderByDescending(landmark => landmark.Stage))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FindBossPosition(landmark) is not { } point || !occupied.Add(point)) continue;
            var tile = map[point.X, point.Y];
            var danger = DangerScale.ToTier(tile.Danger);
            int level = danger switch { DangerTier.High => 12, DangerTier.Severe => 16, _ => 20 };
            bosses.Add(new WorldEpochBossDraft(FormattableString.Invariant($"landmark-{landmark.Center.X}-{landmark.Center.Y}"),
                "boss", point.X, point.Y, tile.Biome, danger, level));
            if (bosses.Count == 16) break;
        }
        if (bosses.Count == 0)
            throw new InvalidDataException("No reachable High-or-higher landmark has a clear boss dodge area.");
        double tileArea = (double)map.Scale.TileSize * map.Scale.TileSize;
        return new WorldEpochDraft(hash, 3, map.Options.Seed,
            plan is null ? 16_384 : plan.TargetArea * tileArea, plan is null ? 1280 : plan.MinimumArea * tileArea,
            "alpha", "storm-bastion", landings, bosses);

        bool Clear(TilePosition point) => gameplay.Traversal.CanOccupy(point.X, point.Y) &&
            gameplay.Regions.Connectivity.AreaAt(point.X, point.Y) == gameplay.Regions.PlayableAreaId;

        TilePosition? FindBossPosition(WorldLandmark landmark)
        {
            var center = landmark.Center;
            if (!map.InBounds(center.X, center.Y) || !float.IsFinite(landmark.Radius) || landmark.Radius <= 0) return null;
            int radius = (int)Math.Min(Math.Max(map.Width, map.Height), Math.Ceiling(landmark.Radius / map.Scale.TileSize));
            long bestDistance = long.MaxValue;
            TilePosition? best = null;
            for (int y = Math.Max(1, center.Y - radius); y <= Math.Min(map.Height - 2, center.Y + radius); y++)
                for (int x = Math.Max(1, center.X - radius); x <= Math.Min(map.Width - 2, center.X + radius); x++)
                {
                    var point = new TilePosition(x, y);
                    long distance = CrossingPlanner.SquaredDistance(point, center);
                    var tile = map[x, y];
                    if (distance > (long)radius * radius || distance >= bestDistance || tile.IsWater ||
                        DangerScale.ToTier(tile.Danger) < DangerTier.High || !DodgeArea(point)) continue;
                    best = point;
                    bestDistance = distance;
                }
            return best;
        }

        bool DodgeArea(TilePosition point)
        {
            for (int y = point.Y - 1; y <= point.Y + 1; y++)
                for (int x = point.X - 1; x <= point.X + 1; x++)
                    if (!Clear(new TilePosition(x, y))) return false;
            return true;
        }
    }

    public void Write(string path)
    {
        using var output = File.Create(path);
        JsonSerializer.Serialize(output, this, Json);
        output.WriteByte((byte)'\n');
    }
}
