using System.Text.Json;

namespace ProceduralWorld.Core.World.Gameplay;

internal sealed record GameplayScale(
    float PlayerRadius,
    float MinimumMovementSpeed,
    float MaximumMovementSpeed,
    float CameraWidth,
    float CameraDepth,
    float EnemyAcquireRange,
    float EnemyFireRange,
    float EnemyBulletRadius,
    float EnemyBulletLifetimeSeconds)
{
    internal static GameplayScale Default { get; } = Load();

    internal float MovementSpeed => (MinimumMovementSpeed + MaximumMovementSpeed) / 2f;
    internal float MinimumObstacleGap => 2f * (PlayerRadius + EnemyBulletRadius);
    internal float MinimumRouteWidth => Math.Max(MinimumObstacleGap, CameraDepth / 7f);
    internal float ArenaRadius => Math.Max(
        (CameraDepth + MinimumRouteWidth) / 2f,
        EnemyAcquireRange + EnemyFireRange);
    internal float ArenaExitWidth => MinimumRouteWidth + Math.Max(2f, MinimumObstacleGap);

    private static GameplayScale Load()
    {
        using var stream = typeof(GameplayScale).Assembly.GetManifestResourceStream("ProceduralWorld.Core.GameplayScale.json")
            ?? throw new InvalidOperationException("The embedded gameplay scale file is missing.");
        using var document = JsonDocument.Parse(stream);
        JsonElement scale = document.RootElement;
        var settings = new GameplayScale(
            Positive(scale, "playerRadius"),
            Positive(scale, "minimumMovementSpeed"),
            Positive(scale, "maximumMovementSpeed"),
            Positive(scale, "cameraWidth"),
            Positive(scale, "cameraDepth"),
            Positive(scale, "enemyAcquireRange"),
            Positive(scale, "enemyFireRange"),
            Positive(scale, "enemyBulletRadius"),
            Positive(scale, "enemyBulletLifetimeSeconds"));

        if (settings.MaximumMovementSpeed < settings.MinimumMovementSpeed || settings.EnemyFireRange > settings.EnemyAcquireRange)
            throw new InvalidDataException("The gameplay scale file contains inconsistent movement speeds or enemy ranges.");
        return settings;
    }

    private static float Positive(JsonElement scale, string name)
    {
        if (!scale.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.Number ||
            !property.TryGetSingle(out float value) || !float.IsFinite(value) || value <= 0f)
        {
            throw new InvalidDataException($"Gameplay scale field '{name}' must be a positive finite number.");
        }
        return value;
    }
}
