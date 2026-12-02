using ProceduralWorld.Core.Archive;
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Tests;

public sealed class AuthoredArenaTests
{
    [Fact]
    public void OffsetWallsKeepRoutesAndAuthoredSocketsClearAfterExport()
    {
        var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
        {
            Seed = 5,
            TerrainLayout = WorldTerrainLayout.TwinPeaks,
            Gameplay = new GameplayProfile { ArenaCoverTemplate = "offset-walls" },
        });
        using var stream = new MemoryStream();
        WorldArchiveWriter.Write(result, stream, new() { SchemaVersion = 2 });
        stream.Position = 0;
        var restored = WorldArchiveReader.Read(stream);
        Assert.True(restored.VerifyIntegrity(out string? error), error);
        var world = restored.Gameplay!;
        var template = Assert.IsType<WorldTemplatePlacement>(world.Landmark.Template);
        var encounter = Assert.Single(world.Encounters, entry => entry.Stage == ProgressionStage.Endgame);
        Assert.Equal("offset-walls", template.TemplateId);
        Assert.Equal(EncounterPattern.RotatingArcs, encounter.Pattern);
        Assert.Equal(template.SpawnSockets, encounter.SpawnPoints);
        Assert.All(encounter.Entrances, entrance =>
            Assert.True(world.Traversal.CanOccupy(entrance.X, entrance.Y, world.Profile.ArenaExitWidth / 2)));
        var walls = world.Obstacles.Where(obstacle => obstacle.ArchetypeId == "court-wall").ToArray();
        Assert.Equal(2, walls.Length);
        float tileSize = world.Traversal.Scale.TileSize;
        Assert.All(walls, wall => Assert.True((world.CollisionAt((int)(wall.WorldX / tileSize), (int)(wall.WorldY / tileSize)) &
            (WorldTileCollision.BlocksWalking | WorldTileCollision.BlocksBullets)) ==
            (WorldTileCollision.BlocksWalking | WorldTileCollision.BlocksBullets)));
    }
}
