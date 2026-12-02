using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class WorldPhaseTests
{
    [Fact]
    public void ASecondBlightPhaseChangesOnlyTheNextBandOfEligibleGround()
    {
        var recipe = WorldRecipe.Create("phase-check", new WorldGenerationOptions { Gameplay = new GameplayProfile() });
        var first = (recipe with { Phase = 3 }).Generate();
        var second = (recipe with { Phase = 4 }).Generate();
        var before = first.Gameplay!;
        var after = second.Gameplay!;
        var center = before.Landmark.Center;
        Assert.Equal(center, after.Landmark.Center);
        Assert.Equal(before.Routes.Select(route => route.Tiles.ToArray()), after.Routes.Select(route => route.Tiles.ToArray()));
        Assert.Equal(before.Obstacles, after.Obstacles);
        Assert.Equal(before.Quality, after.Quality);
        Assert.NotEqual(WorldFingerprint.Compute(first.Map), WorldFingerprint.Compute(second.Map));

        double firstRadius = Math.Min(first.Map.Width, first.Map.Height) * 3 / 16.0;
        double secondRadius = Math.Min(first.Map.Width, first.Map.Height) * 4 / 16.0;
        int changes = 0;
        for (int y = 0; y < first.Map.Height; y++)
            for (int x = 0; x < first.Map.Width; x++)
            {
                var oldTile = first.Map[x, y];
                var newTile = second.Map[x, y];
                Assert.Equal(oldTile.IsWater, newTile.IsWater);
                if (oldTile.Biome == newTile.Biome) continue;
                changes++;
                double distance = Math.Sqrt((x - center.X) * (x - center.X) + (y - center.Y) * (y - center.Y));
                Assert.True(distance > firstRadius && distance <= secondRadius);
                Assert.Equal(BiomeId.Blightlands, newTile.Biome);
                Assert.Equal(oldTile.WithBiome(BiomeId.Blightlands), newTile);
                Assert.Equal(GameplayReservation.None, after.ReservationAt(x, y));
                Assert.Equal(WorldTileCollision.None, after.CollisionAt(x, y));
            }
        Assert.True(changes > 0);
    }
}
