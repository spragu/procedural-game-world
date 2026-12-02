using ProceduralWorld.Core.World.Gameplay;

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
        WorldTerrainLayout.Caldera => "caldera",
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
        WorldTerrainLayout.Caldera when options.DangerSources is null => options with
        {
            DangerSources = [new() { Points = [new(.5f, .5f)], Falloff = .26f }],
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

    internal static float CalderaElevation(float elevation, float seaLevel, float radius)
    {
        // The island sits on a broad platform inside a flooded caldera, with a raised outer rim.
        float island = 1f - Transition(.059f, .081f, radius);
        float basin = Transition(.06f, .076f, radius) * (1f - Transition(.097f, .124f, radius));
        float rim = Transition(.108f, .132f, radius) * (1f - Transition(.142f, .183f, radius));
        // Keep the island platform below the height at which upland rivers originate.
        float terrace = elevation + (seaLevel + .14f - elevation) * island;
        terrace += (MathF.Max(terrace, seaLevel + .2f) - terrace) * rim;
        return terrace + (MathF.Max(0f, seaLevel - .12f) - terrace) * basin;
    }

    internal static bool AllowsEndgame(WorldMap terrain, TilePosition position)
    {
        if (terrain.Options.TerrainLayout != WorldTerrainLayout.Caldera) return true;
        float maximum = Math.Max(terrain.Width, terrain.Height) * .045f;
        float x = position.X + .5f - terrain.Width * .5f;
        float y = position.Y + .5f - terrain.Height * .5f;
        return x * x + y * y <= maximum * maximum;
    }

    private static float Transition(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
