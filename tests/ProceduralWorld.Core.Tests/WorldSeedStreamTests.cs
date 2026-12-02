using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldSeedStreamTests
{
    [Fact]
    public void NamedStreamsKeepTheirIntegerEncodingAndSeparateConsecutiveSeeds()
    {
        var legacy = new WorldGenerationOptions { Seed = 1337 };
        var named = legacy with { SeedStreams = SeedStreamVersion.NamedV1 };
        Assert.Equal(WorldSeedStreams.Noise(legacy, "elevation.warp-y", 13),
            WorldSeedStreams.Noise(legacy with { Seed = 1338 }, "elevation.warp-x", 12));
        Assert.Equal(0x3528587a, WorldSeedStreams.Noise(named, "elevation.warp-x", 12));
        Assert.Equal(WorldSeedStreams.Noise(named, "elevation.warp-x", 12),
            WorldSeedStreams.Noise(named, "elevation.warp-x", 99));
        Assert.NotEqual(WorldSeedStreams.Noise(named, "elevation.warp-y", 13),
            WorldSeedStreams.Noise(named with { Seed = 1338 }, "elevation.warp-x", 12));
    }
}
