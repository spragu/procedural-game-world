using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.World.Gameplay;

/// <summary>Content spacing in square world units for the density-based layout.</summary>
public sealed record GameplayContentDensity
{
    public const int LayoutVersion = 12;
    public const int WeightedLayoutVersion = 13;

    public double AreaPerRegion { get; init; } = 167_772.16;
    public double PlayableAreaPerSite { get; init; } = 74.7 * 42 * 11.3;
    public double AreaPerLandmark { get; init; } = 3_355_443.2;
    public double AreaPerLanding { get; init; } = 2_796_202.67;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SiteDensityVariation { get; init; }

    internal void Validate()
    {
        ValidateArea(AreaPerRegion, nameof(AreaPerRegion));
        ValidateArea(PlayableAreaPerSite, nameof(PlayableAreaPerSite));
        ValidateArea(AreaPerLandmark, nameof(AreaPerLandmark));
        ValidateArea(AreaPerLanding, nameof(AreaPerLanding));
        if (SiteDensityVariation is { } variation && (!double.IsFinite(variation) || variation is < 0 or > 1))
            throw new ArgumentOutOfRangeException(nameof(SiteDensityVariation), "Site density variation must be between zero and one.");
    }

    internal static int Count(double area, double areaPerItem, int minimum, int maximum) =>
        (int)Math.Clamp(Math.Round(area / areaPerItem, MidpointRounding.AwayFromZero), minimum, maximum);

    private static void ValidateArea(double area, string name)
    {
        if (!double.IsFinite(area) || area <= 0)
            throw new ArgumentOutOfRangeException(name, "Area must be positive and finite.");
    }
}
