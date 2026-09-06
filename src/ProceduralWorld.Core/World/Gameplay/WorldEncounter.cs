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

public static class EncounterCatalog
{
    public static EncounterFamily FamilyFor(RegionTheme theme) => theme switch
    {
        RegionTheme.TidalFoundry => EncounterFamily.FoundryConstructs,
        RegionTheme.GlassBarrens => EncounterFamily.PrismWardens,
        RegionTheme.RootboundArchive => EncounterFamily.ArchiveSentinels,
        _ => EncounterFamily.StormWardens,
    };

    public static EncounterPattern PatternFor(EncounterFamily family) => family switch
    {
        EncounterFamily.FoundryConstructs => EncounterPattern.SweepingLanes,
        EncounterFamily.PrismWardens => EncounterPattern.ExpandingRings,
        EncounterFamily.ArchiveSentinels => EncounterPattern.RotatingArcs,
        _ => EncounterPattern.RadialPulses,
    };

    public static string FamilyName(EncounterFamily family) => family switch
    {
        EncounterFamily.FoundryConstructs => "Foundry constructs",
        EncounterFamily.PrismWardens => "Prism wardens",
        EncounterFamily.ArchiveSentinels => "Archive sentinels",
        _ => "Storm wardens",
    };

    public static string PatternName(EncounterPattern pattern) => pattern switch
    {
        EncounterPattern.SweepingLanes => "Sweeping lanes",
        EncounterPattern.ExpandingRings => "Expanding rings",
        EncounterPattern.RotatingArcs => "Rotating arcs",
        _ => "Radial pulses",
    };
}