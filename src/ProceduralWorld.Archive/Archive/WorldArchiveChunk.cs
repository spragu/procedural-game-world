using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Archive;

public sealed class WorldArchiveChunk
{
    public int IndexX { get; }
    public int IndexY { get; }
    public int TileX { get; }
    public int TileY { get; }
    public int Width { get; }
    public int Height { get; }

    public WorldTile[] Tiles { get; }
    public GameplayChunkData? Gameplay { get; }
    public IReadOnlyList<WorldArchiveObject> Objects { get; }

    public WorldArchiveChunk(
        int indexX,
        int indexY,
        int tileX,
        int tileY,
        int width,
        int height,
        WorldTile[] tiles,
        GameplayChunkData? gameplay = null,
        IReadOnlyList<WorldArchiveObject>? objects = null)
    {
        IndexX = indexX;
        IndexY = indexY;
        TileX = tileX;
        TileY = tileY;
        Width = width;
        Height = height;
        Tiles = tiles;
        Gameplay = gameplay;
        Objects = objects ?? Array.Empty<WorldArchiveObject>();
    }

    public WorldTile GetTile(int localX, int localY)
    {
        if ((uint)localX >= (uint)Width || (uint)localY >= (uint)Height)
            throw new ArgumentOutOfRangeException(nameof(localX), $"({localX}, {localY}) outside chunk {Width}x{Height}.");
        return Tiles[localY * Width + localX];
    }
}

public sealed class GameplayChunkData
{
    internal const int ReservationOffset = 8;
    internal const int CompactTileSize = ReservationOffset + 1;

    public ushort[] ClearanceSteps { get; }
    public int[] ConnectedAreas { get; }
    public ushort[] Regions { get; }
    public GameplayReservation[] Reservations { get; }

    public GameplayChunkData(
        ushort[] clearanceSteps,
        int[] connectedAreas,
        ushort[] regions,
        GameplayReservation[] reservations)
    {
        ClearanceSteps = clearanceSteps;
        ConnectedAreas = connectedAreas;
        Regions = regions;
        Reservations = reservations;
    }
}
