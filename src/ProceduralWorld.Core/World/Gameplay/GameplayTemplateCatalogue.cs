using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.World.Gameplay;

internal sealed record GameplayTemplateCatalogue(
    SiteRecipe[] Sites,
    Dictionary<WorldSiteKind, TilePatternLimit> SiteClips,
    Dictionary<RegionTheme, TilePattern> SitesByTheme,
    Dictionary<LandmarkPattern, TilePattern> Landmarks,
    EncounterRecipe[] Encounters)
{
    internal const string ResourceName = "ProceduralWorld.Core.Catalogue.GameplayTemplatesV1.json";
    private static readonly Lazy<GameplayTemplateCatalogue> Embedded = new(Load);
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    internal static GameplayTemplateCatalogue Current => Embedded.Value;

    private static GameplayTemplateCatalogue Load()
    {
        using var stream = typeof(GameplayTemplateCatalogue).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException("The gameplay templates are missing.");
        var catalogue = JsonSerializer.Deserialize<GameplayTemplateCatalogue>(stream, Json)
            ?? throw new InvalidDataException("The gameplay template catalogue is empty.");
        var themes = Enum.GetValues<RegionTheme>();
        var kinds = Enum.GetValues<WorldSiteKind>();
        if (catalogue.Sites.Length != themes.Length * kinds.Length ||
            catalogue.Sites.Select(site => (site.Theme, site.Kind)).Distinct().Count() != catalogue.Sites.Length ||
            catalogue.Sites.Select(site => site.Id).Distinct(StringComparer.Ordinal).Count() != catalogue.Sites.Length ||
            catalogue.Sites.Any(site => string.IsNullOrWhiteSpace(site.Id) || string.IsNullOrWhiteSpace(site.Name) ||
                site.RadiusScale is <= 0 or > 1 || site.MinimumDanger is < 0 or > 1 || site.RarityDenominator < 1) ||
            catalogue.Encounters.Length != themes.Length || catalogue.Encounters.Select(encounter => encounter.Family).Distinct().Count() != themes.Length ||
            catalogue.Encounters.Select(encounter => encounter.Pattern).Distinct().Count() != themes.Length)
            throw new InvalidDataException("Incorrect or duplicate data in the gameplay template catalogue.");
        foreach (var theme in themes)
            if (!catalogue.SitesByTheme.ContainsKey(theme) || !catalogue.Encounters.Any(encounter => encounter.Theme == theme))
                throw new InvalidDataException($"Region theme {theme} is missing gameplay templates.");
        foreach (var pattern in Enum.GetValues<LandmarkPattern>())
            if (!catalogue.Landmarks.ContainsKey(pattern)) throw new InvalidDataException($"Missing landmark template {pattern}.");
        return catalogue;
    }
}

internal sealed record EncounterRecipe(RegionTheme Theme, EncounterFamily Family, EncounterPattern Pattern, string FamilyName, string PatternName);

internal enum TilePatternMetric { Radial, Square, Diamond, Horizontal, Vertical }

internal readonly record struct TilePatternCoordinates(float X, float Y, float Radial)
{
    internal float Measure(TilePatternMetric metric) => metric switch
    {
        TilePatternMetric.Radial => Radial,
        TilePatternMetric.Square => MathF.Max(X, Y),
        TilePatternMetric.Diamond => X + Y,
        TilePatternMetric.Horizontal => X,
        TilePatternMetric.Vertical => Y,
        _ => throw new ArgumentOutOfRangeException(nameof(metric)),
    };
}

internal sealed record TilePatternLimit(TilePatternMetric Metric, float? Minimum, float? Maximum)
{
    internal bool Includes(TilePatternCoordinates coordinates, float radius)
    {
        float distance = coordinates.Measure(Metric);
        return (!Minimum.HasValue || distance > radius * Minimum.Value) &&
               (!Maximum.HasValue || distance <= radius * Maximum.Value);
    }
}

internal sealed record TilePatternStroke(TilePatternMetric Metric, float Centre, TilePatternLimit? When);

internal sealed record TilePattern(float TileLineWidth, float RadiusLineWidth, TilePatternLimit[] Clips, TilePatternStroke[] Strokes)
{
    internal BiomeId? SurfaceAt(float offsetX, float offsetY, float radius, float tileSize, TilePatternLimit? kindClip = null)
    {
        float r = MathF.Sqrt(offsetX * offsetX + offsetY * offsetY);
        if (r > radius) return null;
        var coordinates = new TilePatternCoordinates(MathF.Abs(offsetX), MathF.Abs(offsetY), r);
        if (kindClip is not null && !kindClip.Includes(coordinates, radius)) return null;
        foreach (var limit in Clips)
            if (!limit.Includes(coordinates, radius)) return null;
        float line = Math.Max(tileSize * TileLineWidth, radius * RadiusLineWidth);
        foreach (var stroke in Strokes)
            if (MathF.Abs(coordinates.Measure(stroke.Metric) - radius * stroke.Centre) <= line &&
                (stroke.When is null || stroke.When.Includes(coordinates, radius))) return BiomeId.MeridianInlay;
        return BiomeId.RuinCourt;
    }
}
