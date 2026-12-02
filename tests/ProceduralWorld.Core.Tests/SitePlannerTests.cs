using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class SitePlannerTests
{
    [Theory]
    [InlineData(1337)]
    [InlineData(42)]
    [InlineData(14)]
    public void SitesAreReproducibleSpacedAndEntirelyOutsideProtectedTerrain(int seed)
    {
        var options = new WorldGenerationOptions { Seed = seed, Gameplay = new GameplayProfile() };
        var result = WorldGenerator.GenerateDetailed(options);
        var world = result.Gameplay!;
        string before = WorldFingerprint.Compute(result.Map);
        var sites = world.Sites;
        // Site placement is evaluated before obstacles. Use the same pre-obstacle terrain for this comparison.
        var withoutSites = WorldGenerator.GenerateDetailed(options with { Gameplay = options.Gameplay with { SitesPerRegion = 0 } },
            new WorldGenerationExecutionOptions { ObstacleRules = [] }).Gameplay!;

        Assert.NotEmpty(sites);
        Assert.Contains(sites, site => site.Kind == WorldSiteKind.Discovery);
        Assert.Equal(sites, WorldGenerator.GenerateDetailed(options).Gameplay!.Sites);
        Assert.Equal(sites.Count, sites.Select(site => site.Id).Distinct().Count());
        Assert.Equal(before, WorldFingerprint.Compute(result.Map));
        foreach (var group in sites.GroupBy(site => site.RegionId)) Assert.True(group.Count() <= world.Profile.SitesPerRegion);
        foreach (var site in sites)
        {
            Assert.Equal(world.Regions.Regions[site.RegionId - 1].Theme, site.Theme);
            Assert.Equal(site.RegionId, world.Regions.RegionAt(site.Center.X, site.Center.Y));
            Assert.True(SitePlacement.CanPlace(withoutSites.Regions, withoutSites.Reservations, site.Center, site.Radius + world.Profile.PlayerRadius * 2f));
            Assert.True(world.Traversal.CanOccupy(site.Arrival.X, site.Arrival.Y));
            Assert.True(world.Traversal.CanOccupy(site.Retreat.X, site.Retreat.Y));
            Assert.Same(site, world.SiteAt(site.Center.X, site.Center.Y));
            Assert.False(world.CanSpawnAt(site.Arrival.X, site.Arrival.Y));
            Assert.False(world.CanSpawnAt(site.Retreat.X, site.Retreat.Y));
            Assert.Equal(site.Kind == WorldSiteKind.PublicEvent, world.CanSpawnAt(site.Center.X, site.Center.Y));
            Assert.Equal(site.Danger, result.Map[site.Center.X, site.Center.Y].Danger);
            foreach (var other in sites.Where(other => other.Id != site.Id))
            {
                float distance = MathF.Sqrt(CrossingPlanner.SquaredDistance(site.Center, other.Center)) * world.Traversal.Scale.TileSize;
                Assert.True(distance >= world.Profile.MinimumSiteSpacing);
                Assert.True(distance >= site.Radius + other.Radius + world.Profile.MinimumRouteWidth);
            }
        }
        for (int route = 0; route < world.Routes.Count; route++)
        {
            Assert.Equal(withoutSites.Routes[route].Tiles, world.Routes[route].Tiles);
            foreach (var position in world.Routes[route].Tiles)
                Assert.Equal(withoutSites.Terrain[position.X, position.Y], world.Terrain[position.X, position.Y]);
        }
        Assert.Equal(world.Quality.OptionalSites, sites.Count);
    }

    [Fact]
    public void CatalogHasDistinctRecipesForEveryRegionAndSiteKind()
    {
        var ids = new HashSet<string>();
        foreach (RegionTheme theme in Enum.GetValues<RegionTheme>())
            foreach (WorldSiteKind kind in Enum.GetValues<WorldSiteKind>())
            {
                var recipe = SiteCatalog.Get(theme, kind);
                Assert.True(ids.Add(recipe.Id));
                Assert.True(recipe.RadiusScale > 0f);
                Assert.Equal(kind == WorldSiteKind.DungeonEntrance ? 3 : 1, recipe.RarityDenominator);
            }
    }

    [Fact]
    public void ReservingOneSiteKeepsTheIdentitiesOfEveryOtherSite()
    {
        var map = TraversalTests.Terrain(128, 128, (_, _) => BiomeId.Grassland);
        var profile = TraversalTests.SmallProfile with
        {
            WorldExtent = 128,
            RegionCount = 8,
            MinimumSiteSpacing = 8,
            ContentDensity = new() { PlayableAreaPerSite = 600 },
        };
        var entry = new TilePosition(8, 8);
        var regions = RegionPlanner.Build(TraversalPlanner.Build(map, profile), entry);
        var reservations = new GameplayReservation[map.TileCount];
        var original = SitePlanner.Plan(regions, reservations, entry);
        Assert.True(original.Length > 10);
        var removed = original[^1];
        reservations[map.Index(removed.Center.X, removed.Center.Y)] = GameplayReservation.NoSpawn;
        var changed = SitePlanner.Plan(regions, reservations, entry).ToDictionary(site => site.Center);
        Assert.DoesNotContain(removed.Center, changed.Keys);
        foreach (var survivor in original.SkipLast(1))
            Assert.Equal(survivor.Id, changed[survivor.Center].Id);
        Assert.Equal(changed.Count, changed.Values.Select(site => site.Id).Distinct().Count());
    }

    [Fact]
    public void FullyReservedLandOmitsOptionalContentInsteadOfInvalidatingTheWorld()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        var world = result.Gameplay!;
        var reservations = new GameplayReservation[result.Map.TileCount];
        Array.Fill(reservations, GameplayReservation.NoSpawn);

        Assert.Empty(SitePlanner.Plan(world.Regions, reservations, world.Entry));
    }

    [Fact]
    public void ZeroSiteBudgetDisablesOptionalContent()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile { SitesPerRegion = 0 } });
        var world = result.Gameplay!;
        Assert.Empty(SitePlanner.Plan(world.Regions, world.Reservations, world.Entry));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    public void InvalidSiteBudgetsAreRejected(int count)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameplayProfile { SitesPerRegion = count }.Validate());
    }
}
