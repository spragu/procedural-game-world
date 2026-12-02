namespace ProceduralWorld.Core.World.Gameplay;

internal sealed record GameplayPass<TInput, TOutput>(
    string Name,
    int Version,
    ulong SeedSalt,
    Func<TInput, GameplayPassContext, TOutput> Execute);

internal readonly record struct GameplayPassContext(ulong Seed, CancellationToken CancellationToken,
    GameplayConstructionProfile? ConstructionProfile = null);
