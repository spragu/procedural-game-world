using System.Text.Json.Serialization;

namespace ProceduralWorld.Core.World.Gameplay;

public enum RoadNodeKind : byte { Landing, RegionalJunction, Core }
public enum RoadKind : byte { CoastalApproach, RegionalLoop, InwardApproach }
public enum RoadSurface : byte { HiddenPath, Track, Causeway }

public sealed record WorldRoadNode(int Id, string Name, RoadNodeKind Kind, TilePosition Position, ushort RegionId = 0);
public sealed record WorldRoad(int Id, int FromNodeId, int ToNodeId, RoadKind Kind, WorldRoute Route)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoadSurface? Surface { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? Width { get; init; }
}
public sealed record WorldLanding(int Id, int NodeId, string Name, TilePosition Center, float SafeRadius,
    float TravelSecondsToCore, ushort RegionId = 0);

public sealed record WorldRoadNetwork(
    IReadOnlyList<WorldRoadNode> Nodes,
    IReadOnlyList<WorldRoad> Roads,
    IReadOnlyList<WorldLanding> Landings,
    WorldRoute RegionalLoop,
    float ApproachTravelRatio);
