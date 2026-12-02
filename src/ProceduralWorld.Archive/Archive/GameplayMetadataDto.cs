using System.Text.Json.Serialization;
using ProceduralWorld.Core.World.Gameplay;

namespace ProceduralWorld.Core.Archive;

public sealed class GameplayMetadataDto
{
    public int PlayableAreaId { get; set; }
    public TilePosition Entry { get; set; }
    public WorldLandmark Landmark { get; set; } = null!;
    public List<WorldLandmark> Landmarks { get; set; } = [];
    public List<WorldRoute> Routes { get; set; } = [];
    public List<WorldCrossing> Crossings { get; set; } = [];
    public List<WorldLanding> Landings { get; set; } = [];
    public WorldRoadNetwork? RoadNetwork { get; set; }
    public List<WorldRegion> Regions { get; set; } = [];
    public List<ConnectedArea> ConnectedAreas { get; set; } = [];
    public List<WorldSite> Sites { get; set; } = [];
    public List<WorldEncounter> Encounters { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldParcelPlan? ParcelPlan { get; set; }
    public GameplayQualityReport Quality { get; set; } = null!;
}
