using System.Reflection;
using ProceduralWorld.Core.World;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldGenerationOptionsTests
{
    public static TheoryData<string, float> NonFiniteOptions()
    {
        var cases = new TheoryData<string, float>();
        foreach (PropertyInfo property in typeof(WorldGenerationOptions).GetProperties())
        {
            if (property.PropertyType != typeof(float)) continue;

            foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                cases.Add(property.Name, value);
        }

        return cases;
    }

    [Fact]
    public void ValidateAcceptsDefaults()
    {
        new WorldGenerationOptions().Validate();
    }

    [Theory]
    [MemberData(nameof(NonFiniteOptions))]
    public void ValidateRejectsEveryNonFiniteOption(string propertyName, float value)
    {
        var options = new WorldGenerationOptions();
        typeof(WorldGenerationOptions).GetProperty(propertyName)!.SetValue(options, value);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(options.Validate);

        Assert.Equal(propertyName, exception.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(int.MaxValue)]
    public void ValidateRejectsUnknownShapes(int shape)
    {
        var options = new WorldGenerationOptions { Shape = (ContinentShape)shape };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(options.Validate);

        Assert.Equal(nameof(options.Shape), exception.ParamName);
    }

    [Theory]
    [InlineData(15, 320, "Width")]
    [InlineData(4097, 320, "Width")]
    [InlineData(512, 15, "Height")]
    [InlineData(512, 4097, "Height")]
    public void ValidateRejectsUnsupportedDimensions(int width, int height, string parameter)
    {
        var options = new WorldGenerationOptions { Width = width, Height = height };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(options.Validate);

        Assert.Equal(parameter, exception.ParamName);
    }

    [Fact]
    public void ValidatePreservesRecommendedRatherThanEnforcedRanges()
    {
        var options = new WorldGenerationOptions
        {
            Width = 16,
            Height = 4096,
            RiverCount = 0,
            TerrainScale = 0f,
            CoastWarp = 0.9f,
            MountainStrength = 1.1f,
            TemperatureBias = -1.1f,
            MoistureBias = 1.1f,
            TransitionSoftness = 0.2f,
        };

        options.Validate();
    }

    [Fact]
    public void GenerateValidatesBeforeGenerating()
    {
        var options = new WorldGenerationOptions { SeaLevel = float.NaN };

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => WorldGenerator.Generate(options));

        Assert.Equal(nameof(options.SeaLevel), exception.ParamName);
    }
}