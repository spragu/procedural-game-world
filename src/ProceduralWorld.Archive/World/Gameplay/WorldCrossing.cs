using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.World.Gameplay;

public sealed record WorldCrossing(int Id, TilePosition From, TilePosition To, TilePosition Center, float Width, bool IsRouteRepair = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsFord { get; init; }

    internal float DistanceTo(TilePosition position, float tileSize)
    {
        if (IsFord)
        {
            float x = To.X - From.X, y = To.Y - From.Y;
            float dx = position.X - From.X, dy = position.Y - From.Y;
            float along = Math.Clamp((dx * x + dy * y) / Math.Max(1, x * x + y * y), 0, 1);
            float acrossX = dx - x * along, acrossY = dy - y * along;
            return Math.Max(0, MathF.Sqrt(acrossX * acrossX + acrossY * acrossY) * tileSize - Width / 2);
        }
        bool horizontal = From.Y == To.Y;
        float halfWidth = Width / 2f;
        float minX = horizontal ? Math.Min(From.X, To.X) * tileSize - tileSize / 2f : Center.X * tileSize - halfWidth;
        float maxX = horizontal ? Math.Max(From.X, To.X) * tileSize + tileSize / 2f : Center.X * tileSize + halfWidth;
        float minY = horizontal ? Center.Y * tileSize - halfWidth : Math.Min(From.Y, To.Y) * tileSize - tileSize / 2f;
        float maxY = horizontal ? Center.Y * tileSize + halfWidth : Math.Max(From.Y, To.Y) * tileSize + tileSize / 2f;
        float deltaX = Math.Max(0f, Math.Max(minX - position.X * tileSize, position.X * tileSize - maxX));
        float deltaY = Math.Max(0f, Math.Max(minY - position.Y * tileSize, position.Y * tileSize - maxY));
        return MathF.Sqrt(deltaX * deltaX + deltaY * deltaY);
    }
}
