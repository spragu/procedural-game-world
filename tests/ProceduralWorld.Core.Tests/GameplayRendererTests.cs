using ProceduralWorld.Core.Rendering;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class GameplayRendererTests
{
    [Fact]
    public void ObstacleViewShowsBlockersAndKeepOutAtFullDetailAndInOverview()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Seed = 1337, Gameplay = new GameplayProfile() });
        var gameplay = result.Gameplay!;
        var map = result.Map;
        var entry = gameplay.Entry;
        var obstacle = Enumerable.Range(0, map.TileCount)
            .Select(index => new TilePosition(index % map.Width, index / map.Width))
            .First(tile => tile.X > 0 && tile.Y > 0 && gameplay.CollisionAt(tile.X, tile.Y) != WorldTileCollision.None
                && gameplay.CollisionAt(tile.X - 1, tile.Y - 1) == WorldTileCollision.None);
        var options = new RenderOptions { View = MapView.Obstacles, Gameplay = gameplay };

        var detailed = WorldRenderer.RenderRgba(map, options);
        Assert.Equal(WorldRenderer.ObstacleColor, PixelAt(detailed, map.Index(obstacle.X, obstacle.Y)));
        Assert.Equal(WorldRenderer.ObstacleKeepOutColor, PixelAt(detailed, map.Index(entry.X, entry.Y)));
        Assert.Equal(0f, gameplay.ObstacleKeepOutDistanceAt(entry.X, entry.Y));

        var overview = options with { Region = new RenderRegion(obstacle.X - 1, obstacle.Y - 1, 2, 2, 2) };
        Assert.Equal(WorldRenderer.ObstacleColor, PixelAt(WorldRenderer.RenderRgba(map, overview), 0));
        Assert.True(WorldRenderer.TryPick(map, overview, 0, 0, out var picked, out _));
        Assert.NotEqual(WorldTileCollision.None, gameplay.CollisionAt(picked.X, picked.Y));

        static Rgb PixelAt(byte[] pixels, int index) => new(pixels[index * 4], pixels[index * 4 + 1], pixels[index * 4 + 2]);
    }

    [Theory]
    [InlineData(BiomeId.River)]
    [InlineData(BiomeId.RiverBridge)]
    [InlineData(BiomeId.AncientRoad)]
    [InlineData(BiomeId.RuinCourt)]
    public void OverviewPickingReturnsTheFeatureActuallyRendered(BiomeId feature)
    {
        var terrain = TraversalTests.Terrain(16, 16, (column, row) => column == 3 && row == 3 ? feature : BiomeId.Grassland);
        var options = new RenderOptions { View = MapView.Biome, Relief = 0f, ShowCoastline = false, ShowDangerTint = false, Region = new(0, 0, 16, 16, 4) };
        Assert.True(WorldRenderer.TryPick(terrain, options, 0, 0, out var position, out var tile));
        var pixels = WorldRenderer.RenderRgba(terrain, options);
        var expected = WorldRenderer.RenderRgba(terrain, options with { Region = new(3, 3, 1, 1, 1) });

        Assert.Equal(new TilePosition(3, 3), position);
        Assert.Equal(feature, tile.Biome);
        Assert.Equal(expected, pixels[..4]);
    }

    [Fact]
    public void LastOverviewBlockDoesNotInspectOutsideTheCrop()
    {
        var terrain = TraversalTests.Terrain(16, 16, (column, row) => column == 3 && row == 3 ? BiomeId.RiverBridge : BiomeId.Grassland);
        var options = new RenderOptions { Region = new(0, 0, 3, 3, 4) };

        Assert.True(WorldRenderer.TryPick(terrain, options, 0, 0, out var position, out var tile));
        Assert.Equal(new TilePosition(0, 0), position);
        Assert.Equal(BiomeId.Grassland, tile.Biome);
        Assert.False(WorldRenderer.TryPick(terrain, options, 1, 0, out _, out _));
    }

    [Fact]
    public void GameplayViewsRenderDistinctNonblankBuffersWithoutChangingWorld()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        string before = WorldFingerprint.Compute(result.Map);
        var buffers = new List<byte[]>();
        foreach (MapView view in Enum.GetValues<MapView>().Where(WorldRenderer.RequiresGameplay))
        {
            var buffer = WorldRenderer.RenderRgba(result.Map, new RenderOptions
            {
                View = view, Gameplay = result.Gameplay, Region = RenderRegion.Overview(result.Map, 256),
            });
            int colorCount = buffer.Chunk(4).Select(pixel => Convert.ToHexString(pixel)).Distinct().Count();
            int minimumColors = view is MapView.Traversal or MapView.Reservations ? 2 : 4;
            Assert.True(colorCount >= minimumColors, $"{view} rendered only {colorCount} colors.");
            Assert.DoesNotContain(buffers, previous => previous.AsSpan().SequenceEqual(buffer));
            buffers.Add(buffer);
        }
        Assert.Equal(before, WorldFingerprint.Compute(result.Map));
    }

    [Fact]
    public void GameplayViewRejectsMissingOrMismatchedLayout()
    {
        var terrain = TraversalTests.Terrain(16, 16, (_, _) => BiomeId.Grassland);
        Assert.Throws<ArgumentException>(() => WorldRenderer.RenderRgba(terrain, new RenderOptions { View = MapView.Gameplay }));
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        Assert.Throws<ArgumentException>(() => WorldRenderer.RenderRgba(terrain, new RenderOptions { Gameplay = result.Gameplay }));
    }

    [Fact]
    public void DangerViewCanShowTheRouteToEndgameWithoutLosingTheRawFieldView()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        var world = result.Gameplay!;
        var options = new RenderOptions
        {
            View = MapView.Danger,
            Gameplay = world,
            Region = new(world.Landmark.Center.X, world.Landmark.Center.Y, 1, 1, 1),
        };
        var overlay = WorldRenderer.RenderRgba(result.Map, options);
        var raw = WorldRenderer.RenderRgba(result.Map, options with { ShowProgression = false });

        Assert.NotEqual(raw, overlay);
        Assert.Equal(raw, WorldRenderer.RenderRgba(result.Map, options with { Gameplay = null }));
        Assert.True(WorldRenderer.TryPick(result.Map, options, 0, 0, out var position, out var tile));
        Assert.Equal(world.Landmark.Center, position);
        Assert.Equal(world.Quality.EndgameDanger, tile.Danger);
    }
}
