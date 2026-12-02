namespace ProceduralWorld.Core.World;

internal static class WorldArchetypes
{
    private static readonly DangerPoint WestPeak = new(.34f, .49f);
    private static readonly DangerPoint EastPeak = new(.66f, .51f);
    private static readonly DangerSource Spine = new()
    {
        Points = Array.AsReadOnly(new DangerPoint[] { new(.42f, .29f), new(.51f, .49f), new(.57f, .71f) }),
        Falloff = .28f,
    };

    internal static string Name(WorldTerrainLayout? layout) => layout switch
    {
        null => WorldRecipe.CenteredExpedition,
        WorldTerrainLayout.TwinPeaks => "twin-peaks",
        WorldTerrainLayout.SpineRange => "spine-range",
        _ => throw new ArgumentOutOfRangeException(nameof(layout)),
    };

    internal static WorldGenerationOptions Configure(WorldGenerationOptions options) => options.TerrainLayout switch
    {
        WorldTerrainLayout.TwinPeaks when options.DangerSources is null => options with
        {
            DangerSources = [new() { Points = [WestPeak], Falloff = .23f }, new() { Points = [EastPeak], Falloff = .23f }],
        },
        WorldTerrainLayout.SpineRange => options with
        {
            DangerSources = options.DangerSources ?? [Spine],
            Terraces = (options.Terraces ?? new CliffTerraces()) with { OpenPasses = true },
        },
        _ => options,
    };

    internal static float LandRelief(WorldTerrainLayout? layout, float u, float v) => layout switch
    {
        WorldTerrainLayout.TwinPeaks => .20f * MathF.Max(Hill(WestPeak, .16f, u, v), Hill(EastPeak, .16f, u, v))
            - .065f * Hill(new(.5f, .5f), .12f, u, v),
        WorldTerrainLayout.SpineRange => .24f * HillFromDistance(Spine.DistanceSquared(u, v, 1f, 1f), .12f)
            - .18f * MathF.Max(Hill(new(.476f, .414f), .044f, u, v), Hill(new(.541f, .604f), .047f, u, v)),
        _ => 0f,
    };

    private static float Hill(DangerPoint center, float radius, float u, float v)
    {
        float dx = center.X - u;
        float dy = center.Y - v;
        return HillFromDistance(dx * dx + dy * dy, radius);
    }

    private static float HillFromDistance(float squaredDistance, float radius)
    {
        float t = MathF.Max(0f, 1f - squaredDistance / (radius * radius));
        return t * t;
    }
}
