namespace ProceduralWorld.Core.World.Gameplay;

public sealed record WorldRoute(string Name, IReadOnlyList<TilePosition> Tiles, float Length, float TravelSeconds);
