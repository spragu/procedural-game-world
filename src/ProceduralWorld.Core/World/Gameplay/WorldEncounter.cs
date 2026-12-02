namespace ProceduralWorld.Core.World.Gameplay;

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
