namespace ProceduralWorld.Core.World.Gameplay;

public enum EncounterFamily : byte
{
    FoundryConstructs,
    PrismWardens,
    ArchiveSentinels,
    StormWardens,
}

public enum EncounterPattern : byte
{
    SweepingLanes,
    ExpandingRings,
    RotatingArcs,
    RadialPulses,
}

public sealed record WorldEncounter(
    string Id,
    string Name,
    ushort RegionId,
    EncounterFamily Family,
    EncounterPattern Pattern,
    TilePosition Center,
    float ClearRadius,
    float LeashRadius,
    float ActorRadius,
    DangerTier Tier,
    int ThreatBudget,
    IReadOnlyList<TilePosition> SpawnPoints,
    IReadOnlyList<TilePosition> Entrances)
{
    public int? SiteId { get; init; }
    public ProgressionStage? Stage { get; init; }
}
