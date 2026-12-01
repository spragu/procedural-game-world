namespace ProceduralWorld.Core.World.Gameplay;

internal static partial class GameplayPlanner
{
    private static TilePosition[] ObstacleSightAnchors(ValidatedLayout layout)
    {
        var landings = layout.RoadNetwork?.Landings.Select(landing => landing.Center) ?? [layout.Layout.Entry];
        return landings.Concat(layout.Layout.Landmarks.SelectMany(landmark => landmark.Entrances)).Distinct().ToArray();
    }
}
