using System.Collections.ObjectModel;
using System.Text.Json;
using ProceduralWorld.Core.World.Gameplay.Obstacles;

namespace ProceduralWorld.Core.World.Gameplay;

internal sealed record AuthoredTilePattern(string Id, WorldSiteKind SiteKind, string WallArchetype, string[] Rows)
{
    internal const string ResourceName = "ProceduralWorld.Core.Catalogue.SiteTilePatterns.json";
    private static readonly Lazy<ReadOnlyCollection<AuthoredTilePattern>> Embedded = new(Load);

    internal static AuthoredTilePattern? For(WorldSiteKind kind) => Embedded.Value.FirstOrDefault(pattern => pattern.SiteKind == kind);
    internal static AuthoredTilePattern Get(string id) => Embedded.Value.Single(pattern => pattern.Id == id);

    internal WorldTemplatePlacement Place(TilePosition center, float radius, float tileSize, uint variant)
    {
        int turns = (int)(variant & 3);
        bool mirrored = (variant & 4) != 0;
        var entrances = MarkerTiles('E', center, radius, tileSize, turns, mirrored);
        var sockets = MarkerTiles('S', center, radius, tileSize, turns, mirrored);
        return new(Id, turns, mirrored, Array.AsReadOnly(entrances), Array.AsReadOnly(sockets));
    }

    internal BiomeId? SurfaceAt(float x, float y, float radius, WorldTemplatePlacement placement)
    {
        (x, y) = Rotate(x, y, (4 - placement.QuarterTurns) & 3);
        if (placement.Mirrored) x = -x;
        int half = Rows.Length / 2;
        float stride = Stride(radius);
        int column = (int)MathF.Round(x / stride) + half;
        int row = (int)MathF.Round(y / stride) + half;
        if ((uint)column >= Rows.Length || (uint)row >= Rows.Length) return null;
        return Rows[row][column] switch
        {
            ' ' => null,
            '+' => BiomeId.MeridianInlay,
            _ => BiomeId.RuinCourt,
        };
    }

    internal IEnumerable<ObstacleCandidate> Cover(TilePosition center, float radius, WorldScale scale, WorldTemplatePlacement placement)
    {
        var archetype = ObstacleCatalogue.Authored[WallArchetype];
        foreach (var point in MarkerTiles('#', center, radius, scale.TileSize, placement.QuarterTurns, placement.Mirrored))
        {
            float x = (point.X + .5f) * scale.TileSize;
            float y = (point.Y + .5f) * scale.TileSize;
            yield return new ObstacleCandidate(Id, 0, point.X, point.Y, archetype, x, y, 1f, 0, placement.QuarterTurns * 90f, 0f)
            {
                Authored = true,
            };
        }
    }

    private TilePosition[] MarkerTiles(char marker, TilePosition center, float radius, float tileSize, int quarterTurns, bool mirrored)
    {
        int half = Rows.Length / 2;
        float stride = Stride(radius) / tileSize;
        var points = new List<TilePosition>();
        for (int row = 0; row < Rows.Length; row++)
            for (int column = 0; column < Rows.Length; column++)
            {
                if (Rows[row][column] != marker) continue;
                float x = (column - half) * (mirrored ? -stride : stride);
                float y = (row - half) * stride;
                (x, y) = Rotate(x, y, quarterTurns);
                points.Add(new(center.X + (int)MathF.Round(x), center.Y + (int)MathF.Round(y)));
            }
        return points.Distinct().ToArray();
    }

    private float Stride(float radius) => radius * .85f / (Rows.Length / 2);

    private static (float X, float Y) Rotate(float x, float y, int quarterTurns) => quarterTurns switch
    {
        1 => (-y, x),
        2 => (-x, -y),
        3 => (y, -x),
        _ => (x, y),
    };

    private static ReadOnlyCollection<AuthoredTilePattern> Load()
    {
        using var stream = typeof(AuthoredTilePattern).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException("The authored site tile patterns are missing.");
        var patterns = JsonSerializer.Deserialize<AuthoredTilePattern[]>(stream, GameplayTemplateCatalogue.Json);
        if (patterns is not { Length: > 0 and <= 32 }) throw new InvalidDataException("Invalid site tile pattern count.");
        if (patterns.Select(pattern => pattern.Id).Distinct(StringComparer.Ordinal).Count() != patterns.Length ||
            patterns.Select(pattern => pattern.SiteKind).Distinct().Count() != patterns.Length)
            throw new InvalidDataException("Duplicate site tile pattern id or site kind.");
        foreach (var pattern in patterns)
        {
            if (string.IsNullOrWhiteSpace(pattern.Id) || pattern.Rows is not { Length: >= 3 and <= 31 } ||
                (pattern.Rows.Length & 1) == 0 || pattern.Rows.Any(row => row.Length != pattern.Rows.Length ||
                row.Any(symbol => symbol is not (' ' or '.' or '+' or 'E' or 'S' or '#'))) ||
                pattern.Rows.Sum(row => row.Count(symbol => symbol == 'E')) < 2 || !pattern.Rows.Any(row => row.Contains('S')) ||
                !ObstacleCatalogue.Authored.ContainsKey(pattern.WallArchetype))
                throw new InvalidDataException($"Invalid site tile pattern '{pattern.Id}'.");
        }
        return Array.AsReadOnly(patterns);
    }
}
