namespace ProceduralWorld.Core.World;

internal static class WorldArchetypes
{
    private static readonly DangerPoint WestPeak = new(.34f, .49f);
    private static readonly DangerPoint EastPeak = new(.66f, .51f);

    internal static string Name(WorldTerrainLayout? layout) => layout switch
    {
        null => WorldRecipe.CenteredExpedition,
        WorldTerrainLayout.TwinPeaks => "twin-peaks",
        _ => throw new ArgumentOutOfRangeException(nameof(layout)),
    };

    internal static WorldGenerationOptions Configure(WorldGenerationOptions options) => options.TerrainLayout switch
    {
        WorldTerrainLayout.TwinPeaks when options.DangerSources is null => options with
        {
            DangerSources = [new() { Points = [WestPeak], Falloff = .23f }, new() { Points = [EastPeak], Falloff = .23f }],
        },
        _ => options,
    };

    internal static float LandRelief(WorldTerrainLayout? layout, float u, float v) => layout switch
    {
        WorldTerrainLayout.TwinPeaks => .20f * MathF.Max(Hill(WestPeak, .16f, u, v), Hill(EastPeak, .16f, u, v))
            - .065f * Hill(new(.5f, .5f), .12f, u, v),
        _ => 0f,
    };

    private static float Hill(DangerPoint center, float radius, float u, float v)
    {
        float dx = center.X - u;
        float dy = center.Y - v;
        float t = MathF.Max(0f, 1f - (dx * dx + dy * dy) / (radius * radius));
        return t * t;
    }
}
