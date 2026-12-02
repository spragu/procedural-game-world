using System.Text.Json;
using System.Text.Json.Serialization;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Archive;

/// <summary>The fixed schema 2 contract for recorded generator options.</summary>
internal sealed class WorldArchiveGenerationOptionsConverter : JsonConverter<WorldGenerationOptions>
{
    public override bool HandleNull => true;

    public override WorldGenerationOptions Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        try
        {
            return ReadOptions(document.RootElement);
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidDataException("Archive option has an invalid JSON value type.", exception);
        }
    }

    private static WorldGenerationOptions ReadOptions(JsonElement element)
    {
        var root = ReadFields(element, "options", 26);
        bool hasTerraces = root.TryGetValue("terraces", out var terraces);
        bool hasSources = root.TryGetValue("dangerSources", out var sources);
        bool hasLayout = root.TryGetValue("terrainLayout", out var layout);
        bool hasSimulation = root.TryGetValue("useCoarseSimulation", out var simulation);
        bool hasWind = root.TryGetValue("prevailingWind", out var wind);
        bool hasSeedStreams = root.TryGetValue("seedStreams", out var seedStreams);
        bool hasWaterFeatures = root.TryGetValue("useFordsAndWaterfalls", out var waterFeatures);
        int width = Field(root, "width").GetInt32();
        int height = Field(root, "height").GetInt32();
        var result = new WorldGenerationOptions
        {
            Seed = Field(root, "seed").GetInt32(),
            PrevailingWind = !hasWind ? WindDirection.WestToEast : wind.GetString() switch
            {
                "EastToWest" => WindDirection.EastToWest,
                "NorthToSouth" => WindDirection.NorthToSouth,
                "SouthToNorth" => WindDirection.SouthToNorth,
                _ => throw new InvalidDataException("Unknown prevailing wind direction."),
            },
            SeedStreams = !hasSeedStreams ? SeedStreamVersion.LegacyOffsets : seedStreams.GetString() == "NamedV1"
                ? SeedStreamVersion.NamedV1 : throw new InvalidDataException("Unknown seed stream version."),
            Width = width,
            Height = height,
            Size = ReadSize(Field(root, "size")),
            Shape = Field(root, "shape").GetString() switch
            {
                "Island" => ContinentShape.Island,
                "Continent" => ContinentShape.Continent,
                "Archipelago" => ContinentShape.Archipelago,
                _ => throw new InvalidDataException("Archive options contain an unknown continent shape."),
            },
            Gameplay = ReadGameplay(Field(root, "gameplay")),
            Terraces = hasTerraces ? ReadTerraces(terraces) : null,
            DangerSources = hasSources ? ReadDangerSources(sources) : null,
            UseCoarseSimulation = hasSimulation && simulation.GetBoolean(),
            UseFordsAndWaterfalls = hasWaterFeatures && waterFeatures.GetBoolean(),
            TerrainLayout = hasLayout ? layout.GetString() switch
            {
                "TwinPeaks" => WorldTerrainLayout.TwinPeaks,
                "SpineRange" => WorldTerrainLayout.SpineRange,
                "Caldera" => WorldTerrainLayout.Caldera,
                "IslandChain" => WorldTerrainLayout.IslandChain,
                "Frontier" => WorldTerrainLayout.Frontier,
                _ => throw new InvalidDataException("Archive options contain an unknown terrain layout."),
            } : null,
            OceanRim = Field(root, "oceanRim").GetSingle(),
            SeaLevel = Field(root, "seaLevel").GetSingle(),
            TerrainScale = Field(root, "terrainScale").GetSingle(),
            CoastWarp = Field(root, "coastWarp").GetSingle(),
            MountainStrength = Field(root, "mountainStrength").GetSingle(),
            LatitudeStrength = Field(root, "latitudeStrength").GetSingle(),
            TemperatureBias = Field(root, "temperatureBias").GetSingle(),
            MoistureBias = Field(root, "moistureBias").GetSingle(),
            RiverCount = Field(root, "riverCount").GetInt32(),
            TransitionSoftness = Field(root, "transitionSoftness").GetSingle(),
            DifficultyStrength = Field(root, "difficultyStrength").GetSingle(),
            DifficultyCurve = Field(root, "difficultyCurve").GetSingle(),
            DifficultyWarp = Field(root, "difficultyWarp").GetSingle(),
        };

        if (root.Count != 19 + (hasTerraces ? 1 : 0) + (hasSources ? 1 : 0) + (hasLayout ? 1 : 0)
            + (hasSimulation ? 1 : 0) + (hasWaterFeatures ? 1 : 0) + (hasSeedStreams ? 1 : 0) + (hasWind ? 1 : 0))
            throw new InvalidDataException("Archive options contain an unknown field.");
        if (result.Width != width || result.Height != height)
            throw new InvalidDataException("Archive option dimensions disagree with the physical size.");

        return result;
    }

    public override void Write(Utf8JsonWriter writer, WorldGenerationOptions value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("seed", value.Seed);
        writer.WriteNumber("width", value.Width);
        writer.WriteNumber("height", value.Height);
        writer.WritePropertyName("size");
        if (value.Size is { } size)
        {
            writer.WriteStartObject();
            writer.WriteNumber("width", size.Width);
            writer.WriteNumber("height", size.Height);
            writer.WriteNumber("tileSize", size.TileSize);
            writer.WriteEndObject();
        }
        else
        {
            writer.WriteNullValue();
        }
        writer.WriteString("shape", value.Shape switch
        {
            ContinentShape.Island => "Island",
            ContinentShape.Continent => "Continent",
            ContinentShape.Archipelago => "Archipelago",
            _ => throw new InvalidDataException("Archive options contain an unknown continent shape."),
        });
        writer.WritePropertyName("gameplay");
        WriteGameplay(writer, value.Gameplay);
        writer.WriteNumber("oceanRim", value.OceanRim);
        writer.WriteNumber("seaLevel", value.SeaLevel);
        writer.WriteNumber("terrainScale", value.TerrainScale);
        writer.WriteNumber("coastWarp", value.CoastWarp);
        writer.WriteNumber("mountainStrength", value.MountainStrength);
        writer.WriteNumber("latitudeStrength", value.LatitudeStrength);
        writer.WriteNumber("temperatureBias", value.TemperatureBias);
        writer.WriteNumber("moistureBias", value.MoistureBias);
        writer.WriteNumber("riverCount", value.RiverCount);
        writer.WriteNumber("transitionSoftness", value.TransitionSoftness);
        writer.WriteNumber("difficultyStrength", value.DifficultyStrength);
        writer.WriteNumber("difficultyCurve", value.DifficultyCurve);
        writer.WriteNumber("difficultyWarp", value.DifficultyWarp);
        if (value.Terraces is { } terraces)
        {
            writer.WriteStartObject("terraces");
            writer.WriteNumber("elevationScale", terraces.ElevationScale);
            writer.WriteNumber("stepHeight", terraces.StepHeight);
            writer.WriteNumber("blockingGrade", terraces.BlockingGrade);
            if (terraces.OpenPasses) writer.WriteBoolean("openPasses", true);
            writer.WriteEndObject();
        }
        if (value.DangerSources is { } sources) WriteDangerSources(writer, sources);
        if (value.TerrainLayout is { } layout) writer.WriteString("terrainLayout", layout.ToString());
        if (value.UseCoarseSimulation) writer.WriteBoolean("useCoarseSimulation", true);
        if (value.UseFordsAndWaterfalls) writer.WriteBoolean("useFordsAndWaterfalls", true);
        if (value.SeedStreams != SeedStreamVersion.LegacyOffsets) writer.WriteString("seedStreams", value.SeedStreams.ToString());
        if (value.PrevailingWind != WindDirection.WestToEast) writer.WriteString("prevailingWind", value.PrevailingWind.ToString());
        writer.WriteEndObject();
    }

    private static IReadOnlyList<DangerSource> ReadDangerSources(JsonElement sources)
    {
        int count = sources.GetArrayLength();
        if (count is < 1 or > DangerSource.MaximumSources) throw new JsonException("Invalid danger source count.");
        var result = new DangerSource[count];
        int index = 0;
        foreach (var source in sources.EnumerateArray())
        {
            var fields = ReadFields(source, "dangerSource", 3);
            var coordinates = Field(fields, "points");
            int pointCount = coordinates.GetArrayLength();
            if (pointCount is < 1 or > DangerSource.MaximumPoints) throw new JsonException("Invalid danger source point count.");
            var points = new DangerPoint[pointCount];
            int point = 0;
            foreach (var position in coordinates.EnumerateArray())
            {
                var positionFields = ReadFields(position, "dangerPoint", 2);
                points[point++] = new(Field(positionFields, "x").GetSingle(), Field(positionFields, "y").GetSingle());
            }
            var falloff = Field(fields, "falloff");
            result[index++] = new DangerSource
            {
                Points = Array.AsReadOnly(points),
                Falloff = falloff.ValueKind == JsonValueKind.Null ? null : falloff.GetSingle(),
                Strength = Field(fields, "strength").GetSingle(),
            };
        }
        return Array.AsReadOnly(result);
    }

    private static void WriteDangerSources(Utf8JsonWriter writer, IReadOnlyList<DangerSource> sources)
    {
        writer.WriteStartArray("dangerSources");
        foreach (var source in sources)
        {
            writer.WriteStartObject();
            writer.WriteStartArray("points");
            foreach (var point in source.Points)
            {
                writer.WriteStartObject();
                writer.WriteNumber("x", point.X);
                writer.WriteNumber("y", point.Y);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            if (source.Falloff is { } falloff) writer.WriteNumber("falloff", falloff);
            else writer.WriteNull("falloff");
            writer.WriteNumber("strength", source.Strength);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static CliffTerraces ReadTerraces(JsonElement terraces)
    {
        var fields = ReadFields(terraces, "terraces", 4);
        bool hasPasses = fields.TryGetValue("openPasses", out var passes);
        if (fields.Count != (hasPasses ? 4 : 3)) throw new JsonException("Unexpected terrace fields.");
        return new CliffTerraces
        {
            ElevationScale = Field(fields, "elevationScale").GetSingle(),
            StepHeight = Field(fields, "stepHeight").GetSingle(),
            BlockingGrade = Field(fields, "blockingGrade").GetSingle(),
            OpenPasses = hasPasses && passes.GetBoolean(),
        };
    }

    private static WorldSize? ReadSize(JsonElement size)
    {
        if (size.ValueKind == JsonValueKind.Null)
            return null;

        var fields = ReadFields(size, "size", 3);
        return new WorldSize(Field(fields, "width").GetSingle(), Field(fields, "height").GetSingle(),
            Field(fields, "tileSize").GetSingle());
    }

    private static GameplayProfile? ReadGameplay(JsonElement gameplay)
    {
        if (gameplay.ValueKind == JsonValueKind.Null)
            return null;

        var fields = ReadFields(gameplay, "gameplay", 22);
        bool hasDensity = fields.TryGetValue("contentDensity", out var contentDensity);
        bool hasThemes = fields.TryGetValue("useCatalogueThemes", out var themes);
        bool hasTerrainRegions = fields.TryGetValue("followTerrainRegions", out var terrainRegions);
        bool hasTemplates = fields.TryGetValue("useAuthoredTemplates", out var templates);
        bool hasArena = fields.TryGetValue("arenaCoverTemplate", out var arena);
        bool hasExtraObstacles = fields.TryGetValue("extraObstacles", out var extraObstacles);
        bool hasTerrainAwareRoads = fields.TryGetValue("terrainAwareRoads", out var terrainAwareRoads);
        bool hasRoadHierarchy = fields.TryGetValue("useRoadHierarchy", out var hierarchy);
        bool hasCoarseRoadSearch = fields.TryGetValue("useCoarseRoadSearch", out var coarseRoadSearch);
        bool hasProvinces = fields.TryGetValue("useBiomeProvinces", out var provinces);
        var result = new GameplayProfile
        {
            WorldExtent = Field(fields, "worldExtent").GetSingle(),
            PlayerRadius = Field(fields, "playerRadius").GetSingle(),
            MovementSpeed = Field(fields, "movementSpeed").GetSingle(),
            MinimumRouteWidth = Field(fields, "minimumRouteWidth").GetSingle(),
            ArenaRadius = Field(fields, "arenaRadius").GetSingle(),
            ArenaExitWidth = Field(fields, "arenaExitWidth").GetSingle(),
            MinimumLandmarkDistance = Field(fields, "minimumLandmarkDistance").GetSingle(),
            MaximumStarterDanger = Field(fields, "maximumStarterDanger").GetSingle(),
            RegionCount = Field(fields, "regionCount").GetInt32(),
            SitesPerRegion = Field(fields, "sitesPerRegion").GetInt32(),
            MinimumSiteSpacing = Field(fields, "minimumSiteSpacing").GetSingle(),
            CoastalLandingCount = Field(fields, "coastalLandingCount").GetInt32(),
            ContentDensity = hasDensity ? ReadDensity(contentDensity) : null,
            UseCatalogueThemes = hasThemes && themes.GetBoolean(),
            FollowTerrainRegions = hasTerrainRegions && terrainRegions.GetBoolean(),
            UseAuthoredTemplates = hasTemplates && templates.GetBoolean(),
            ArenaCoverTemplate = hasArena ? arena.GetString() ?? throw new InvalidDataException("Arena cover template must be a string.") : null,
            ExtraObstacles = hasExtraObstacles ? ReadObstacleLayers(extraObstacles.GetString()) : WorldObstacleLayers.None,
            TerrainAwareRoads = hasTerrainAwareRoads && terrainAwareRoads.GetBoolean(),
            UseRoadHierarchy = hasRoadHierarchy && hierarchy.GetBoolean(),
            UseCoarseRoadSearch = hasCoarseRoadSearch && coarseRoadSearch.GetBoolean(),
            UseBiomeProvinces = hasProvinces && provinces.GetBoolean(),
        };
        if (fields.Count != 12 + (hasDensity ? 1 : 0) + (hasThemes ? 1 : 0) + (hasTerrainRegions ? 1 : 0)
            + (hasTemplates ? 1 : 0) + (hasArena ? 1 : 0) + (hasExtraObstacles ? 1 : 0) + (hasTerrainAwareRoads ? 1 : 0)
            + (hasRoadHierarchy ? 1 : 0) + (hasCoarseRoadSearch ? 1 : 0) + (hasProvinces ? 1 : 0))
            throw new InvalidDataException("Archive option 'gameplay' contains an unknown field.");
        return result;
    }

    private static WorldObstacleLayers ReadObstacleLayers(string? text)
    {
        if (!Enum.TryParse<WorldObstacleLayers>(text, out var layers) || layers == WorldObstacleLayers.None ||
            (layers & ~(WorldObstacleLayers.Low | WorldObstacleLayers.Concealment | WorldObstacleLayers.Hazards |
                WorldObstacleLayers.SignatureBiomes)) != 0 || layers.ToString() != text)
            throw new InvalidDataException("Invalid obstacle layers.");
        return layers;
    }

    private static GameplayContentDensity ReadDensity(JsonElement density)
    {
        var fields = ReadFields(density, "contentDensity", 5);
        bool hasVariation = fields.TryGetValue("siteDensityVariation", out var variation);
        if (fields.Count == 5 && !hasVariation)
            throw new InvalidDataException("Archive option 'contentDensity' contains an unknown field.");
        return new GameplayContentDensity
        {
            AreaPerRegion = Field(fields, "areaPerRegion").GetDouble(),
            PlayableAreaPerSite = Field(fields, "playableAreaPerSite").GetDouble(),
            AreaPerLandmark = Field(fields, "areaPerLandmark").GetDouble(),
            AreaPerLanding = Field(fields, "areaPerLanding").GetDouble(),
            SiteDensityVariation = hasVariation ? variation.GetDouble() : null,
        };
    }

    private static void WriteGameplay(Utf8JsonWriter writer, GameplayProfile? profile)
    {
        if (profile is null)
        {
            writer.WriteNullValue();
            return;
        }
        writer.WriteStartObject();
        writer.WriteNumber("worldExtent", profile.WorldExtent);
        writer.WriteNumber("playerRadius", profile.PlayerRadius);
        writer.WriteNumber("movementSpeed", profile.MovementSpeed);
        writer.WriteNumber("minimumRouteWidth", profile.MinimumRouteWidth);
        writer.WriteNumber("arenaRadius", profile.ArenaRadius);
        writer.WriteNumber("arenaExitWidth", profile.ArenaExitWidth);
        writer.WriteNumber("minimumLandmarkDistance", profile.MinimumLandmarkDistance);
        writer.WriteNumber("maximumStarterDanger", profile.MaximumStarterDanger);
        writer.WriteNumber("regionCount", profile.RegionCount);
        writer.WriteNumber("sitesPerRegion", profile.SitesPerRegion);
        writer.WriteNumber("minimumSiteSpacing", profile.MinimumSiteSpacing);
        writer.WriteNumber("coastalLandingCount", profile.CoastalLandingCount);
        if (profile.ContentDensity is { } density)
        {
            writer.WriteStartObject("contentDensity");
            writer.WriteNumber("areaPerRegion", density.AreaPerRegion);
            writer.WriteNumber("playableAreaPerSite", density.PlayableAreaPerSite);
            writer.WriteNumber("areaPerLandmark", density.AreaPerLandmark);
            writer.WriteNumber("areaPerLanding", density.AreaPerLanding);
            if (density.SiteDensityVariation is { } variation) writer.WriteNumber("siteDensityVariation", variation);
            writer.WriteEndObject();
        }
        if (profile.UseCatalogueThemes) writer.WriteBoolean("useCatalogueThemes", true);
        if (profile.FollowTerrainRegions) writer.WriteBoolean("followTerrainRegions", true);
        if (profile.UseAuthoredTemplates) writer.WriteBoolean("useAuthoredTemplates", true);
        if (profile.ArenaCoverTemplate is { } arena) writer.WriteString("arenaCoverTemplate", arena);
        if (profile.ExtraObstacles != WorldObstacleLayers.None) writer.WriteString("extraObstacles", profile.ExtraObstacles.ToString());
        if (profile.TerrainAwareRoads) writer.WriteBoolean("terrainAwareRoads", true);
        if (profile.UseRoadHierarchy) writer.WriteBoolean("useRoadHierarchy", true);
        if (profile.UseCoarseRoadSearch) writer.WriteBoolean("useCoarseRoadSearch", true);
        if (profile.UseBiomeProvinces) writer.WriteBoolean("useBiomeProvinces", true);
        writer.WriteEndObject();
    }

    private static Dictionary<string, JsonElement> ReadFields(JsonElement element, string name, int maximumFields)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Archive option '{name}' must be an object.");

        var fields = new Dictionary<string, JsonElement>(maximumFields, StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!fields.TryAdd(property.Name, property.Value))
                throw new InvalidDataException($"Archive option '{property.Name}' is duplicated in '{name}'.");
            if (fields.Count > maximumFields)
                throw new InvalidDataException($"Archive option '{name}' contains extra fields.");
        }
        return fields;
    }

    private static JsonElement Field(Dictionary<string, JsonElement> fields, string name) =>
        fields.TryGetValue(name, out var value)
            ? value
            : throw new InvalidDataException($"Archive option '{name}' is required.");
}
