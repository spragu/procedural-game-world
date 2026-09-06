using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class ContentRendererTests
{
    [Fact]
    public void SitesAndEncounterViewsAreDistinctAndLeaveTerrainUnchanged()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        var world = result.Gameplay!;
        string before = WorldFingerprint.Compute(result.Map);
        var options = new RenderOptions { Gameplay = world, Region = RenderRegion.Overview(result.Map, 256) };

        var sites = WorldRenderer.RenderRgba(result.Map, options with { View = MapView.Sites });
        var encounters = WorldRenderer.RenderRgba(result.Map, options with { View = MapView.Encounters });

        Assert.False(sites.AsSpan().SequenceEqual(encounters));
        Assert.True(sites.Chunk(4).Select(pixel => Convert.ToHexString(pixel)).Distinct().Count() > 10);
        Assert.True(encounters.Chunk(4).Select(pixel => Convert.ToHexString(pixel)).Distinct().Count() > 10);
        Assert.Equal(before, WorldFingerprint.Compute(result.Map));
    }

    [Fact]
    public void SpawnPointsAndProtectedArrivalsHaveDifferentEncounterColors()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        var world = result.Gameplay!;
        var encounter = world.Encounters.First(encounter => encounter.SiteId.HasValue);
        var spawn = encounter.SpawnPoints[0];
        var arrival = encounter.Entrances[0];
        var options = new RenderOptions { Gameplay = world, View = MapView.Encounters };

        var spawnPixel = WorldRenderer.RenderRgba(result.Map, options with { Region = new(spawn.X, spawn.Y, 1, 1, 1) });
        var arrivalPixel = WorldRenderer.RenderRgba(result.Map, options with { Region = new(arrival.X, arrival.Y, 1, 1, 1) });

        Assert.Equal(new byte[] { 245, 248, 238, 255 }, spawnPixel);
        Assert.Equal(new byte[] { 213, 120, 142, 255 }, arrivalPixel);
    }

    [Fact]
    public void SitePickingUsesTheDisplayedFeatureInAnOverview()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        var world = result.Gameplay!;
        var site = world.Sites.First(site => site.Kind == WorldSiteKind.Discovery);
        var options = new RenderOptions { View = MapView.Sites, Gameplay = world, Region = new(site.Center.X - 1, site.Center.Y - 1, 4, 4, 4) };

        Assert.True(WorldRenderer.TryPick(result.Map, options, 0, 0, out var picked, out _));
        Assert.Same(site, world.SiteAt(picked.X, picked.Y));
        var overview = WorldRenderer.RenderRgba(result.Map, options);
        Assert.Equal(4, overview.Length);
    }

    [Fact]
    public void SelectedSiteIsHighlightedWithoutChangingWorldIdentity()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        var site = result.Gameplay!.Sites.First(site => site.Kind == WorldSiteKind.Discovery);
        string before = WorldFingerprint.Compute(result.Map);
        var options = new RenderOptions { View = MapView.Sites, Gameplay = result.Gameplay, Region = new(site.Center.X, site.Center.Y, 1, 1, 1) };

        var original = WorldRenderer.RenderRgba(result.Map, options);
        var selected = WorldRenderer.RenderRgba(result.Map, options with { SelectedSiteId = site.Id });

        Assert.Equal(new byte[] { 250, 249, 235, 255 }, selected);
        Assert.NotEqual(original, selected);
        Assert.Equal(before, WorldFingerprint.Compute(result.Map));
    }

    [Fact]
    public void RegionalSitesHaveDistinctPassableTerrainPatterns()
    {
        var signatures = new HashSet<string>();
        foreach (RegionTheme theme in Enum.GetValues<RegionTheme>())
        {
            var site = new WorldSite(1, "test", "Test", WorldSiteKind.PublicEvent, theme, 1, new(16, 16), 12f, new(8, 16), 0.5f);
            var samples = new List<int>();
            for (int row = -12; row <= 12; row++)
                for (int column = -12; column <= 12; column++)
                {
                    var surface = SiteTemplate.SurfaceAt(site, column, row, 1f);
                    samples.Add(surface.HasValue ? (int)surface.Value : -1);
                    if (surface.HasValue) Assert.True(Biomes.Get(surface.Value).IsPassable);
                }
            Assert.Contains((int)BiomeId.MeridianInlay, samples);
            Assert.True(signatures.Add(string.Join(',', samples)));
        }
    }
}