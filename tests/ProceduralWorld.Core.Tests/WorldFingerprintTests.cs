using System.Runtime.CompilerServices;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldFingerprintTests
{
    public static TheoryData<string> OptionNames()
    {
        var cases = new TheoryData<string>();
        foreach (var property in typeof(WorldGenerationOptions).GetProperties()) cases.Add(property.Name);
        return cases;
    }

    [Fact]
    public void CanonicalTileEncodingHasNoStructPadding()
    {
        var tile = new WorldTile(BiomeId.TemperateForest, 1f, 1f, 0f, 513f, 0.5f, 0.25f, 0.2f);
        var bytes = new byte[WorldTile.CanonicalSize];

        tile.WriteCanonical(bytes);

        Assert.Equal(new byte[] { 13, 255, 0, 128, 51, 255, 255, 1, 2, 0, 8 }, bytes);
        Assert.Equal(12, Unsafe.SizeOf<WorldTile>());
    }

    [Theory]
    [MemberData(nameof(OptionNames))]
    public void EveryGenerationOptionContributesToFingerprint(string propertyName)
    {
        var original = new WorldGenerationOptions { Width = 16, Height = 16 };
        var changed = original with { };
        var property = typeof(WorldGenerationOptions).GetProperty(propertyName)!;
        object? value = property.GetValue(changed);
        property.SetValue(changed, value switch
        {
            int integer => integer + 1,
            float number => number + 0.005f,
            bool flag => !flag,
            ContinentShape => ContinentShape.Island,
            SeedStreamVersion => SeedStreamVersion.NamedV1,
            WindDirection => WindDirection.NorthToSouth,
            null when property.PropertyType == typeof(GameplayProfile) => new GameplayProfile { WorldExtent = 16f },
            null when property.PropertyType == typeof(WorldSize?) => new WorldSize(16f, 16f, 1f),
            null when property.PropertyType == typeof(CliffTerraces) => new CliffTerraces(),
            null when property.PropertyType == typeof(IReadOnlyList<DangerSource>) => new DangerSource[] { new() { Points = [new(.5f, .5f)] } },
            null when property.PropertyType == typeof(WorldTerrainLayout?) => WorldTerrainLayout.TwinPeaks,
            _ => throw new InvalidOperationException($"Missing fingerprint test value for {propertyName}."),
        });

        var originalMap = new WorldMap(original, new WorldTile[original.Width * original.Height]);
        var changedMap = new WorldMap(changed, new WorldTile[changed.Width * changed.Height]);

        Assert.NotEqual(WorldFingerprint.Compute(originalMap), WorldFingerprint.Compute(changedMap));
    }

    [Fact]
    public void EveryStoredTileFieldContributesToFingerprint()
    {
        var options = new WorldGenerationOptions { Width = 16, Height = 16 };
        WorldTile[] variants =
        [
            new(BiomeId.Grassland, 0f, 0f, 0f, 0f, 0f, 0f, 0f),
            new(BiomeId.DeepOcean, 1f, 0f, 0f, 0f, 0f, 0f, 0f),
            new(BiomeId.DeepOcean, 0f, 1f, 0f, 0f, 0f, 0f, 0f),
            new(BiomeId.DeepOcean, 0f, 0f, 1f, 0f, 0f, 0f, 0f),
            new(BiomeId.DeepOcean, 0f, 0f, 0f, 1f, 0f, 0f, 0f),
            new(BiomeId.DeepOcean, 0f, 0f, 0f, 0f, 1f, 0f, 0f),
            new(BiomeId.DeepOcean, 0f, 0f, 0f, 0f, 0f, 1f, 0f),
            new(BiomeId.DeepOcean, 0f, 0f, 0f, 0f, 0f, 0f, 1f),
        ];
        string original = WorldFingerprint.Compute(new WorldMap(options, new WorldTile[256]));

        foreach (var variant in variants)
        {
            var tiles = new WorldTile[256];
            tiles[^1] = variant;
            Assert.NotEqual(original, WorldFingerprint.Compute(new WorldMap(options, tiles)));
        }
    }

    [Fact]
    public void GeneratorVersionContributesToFingerprint()
    {
        var options = new WorldGenerationOptions { Width = 16, Height = 16 };
        var tiles = new WorldTile[256];

        Assert.NotEqual(
            WorldFingerprint.Compute(new WorldMap(options, tiles, generatorVersion: 1)),
            WorldFingerprint.Compute(new WorldMap(options, tiles, generatorVersion: 2)));
    }

    [Fact]
    public void LastPartialBlockIsIncluded()
    {
        var options = new WorldGenerationOptions { Width = 17, Height = 17 };
        var original = new WorldMap(options, new WorldTile[289]);
        var tiles = new WorldTile[289];
        tiles[^1] = new WorldTile(BiomeId.Lake, 0f, 0f, 0f, 0f, 0f, 0f, 0f);

        Assert.NotEqual(WorldFingerprint.Compute(original), WorldFingerprint.Compute(new WorldMap(options, tiles)));
    }

    [Fact]
    public void FingerprintingHonorsCancellation()
    {
        var options = new WorldGenerationOptions { Width = 16, Height = 16 };
        var map = new WorldMap(options, new WorldTile[256]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var exception = Assert.Throws<OperationCanceledException>(() => WorldFingerprint.Compute(map, cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }
}
