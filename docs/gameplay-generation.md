# Gameplay-first generation

Gameplay construction is part of the world generator, not an overlay-only analysis.
It can change landmass structure, lay stone crossings and causeways, build three
staged landmark courts, and make the landing safe. Older seed layouts are not a compatibility
requirement. Repeatability within a generator/layout version still matters.

## API

```csharp
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

var options = new WorldGenerationOptions
{
    Seed = 1337,
    Width = 512,
    Height = 320,
    Gameplay = new GameplayProfile
    {
        WorldExtent = 1024f,
        PlayerRadius = 1f,
        ArenaRadius = 24f,
        RegionCount = 12,
    },
};

WorldGenerationResult result = WorldGenerator.GenerateDetailed(options);
GameplayWorld world = result.Gameplay!;
TilePosition entry = world.Entry;
bool fits = world.Traversal.CanOccupy(entry.X, entry.Y);
bool spawnAllowed = world.CanSpawnAt(entry.X, entry.Y);
string identity = WorldFingerprint.Compute(result.Map);
IReadOnlyList<WorldLandmark> progression = world.Landmarks;
WorldLandmark endgame = world.Landmark;
```

The default atlas requests a gameplay profile. Set `Gameplay = null` in the core
or uncheck **Construct playable world** in the atlas for terrain-only generation.
The profile and layout version are included in the world fingerprint. Generator
version is 7, gameplay layout version is 10, and fingerprint format is 5.

Gameplay runs eight versioned passes in order. Crossings prepare terrain for route
search, progression places the entry and landmarks, construction builds the
routes and regional road network, and the initial regions pass checks reachability
and clearance. Sites and encounters are placed before obstacles. The final traversal
pass rebuilds clearance and regions, and obstacle validation checks reachability,
roads, and spawn points. Each pass has a stable seed
domain and a typed result for the next pass. The archive manifest records their versions.

The movement table in `catalogue/traversal.json` blocks deep ocean, ocean, lakes,
and rivers. Shallows, coral reefs, streams, and glaciers allow walking at 65%, 60%,
75%, and 80% of normal speed, respectively. Route travel times account for these
speeds. Landing pads and landmark footprints are selected using dry-ground
clearance, while roads can cross ice.

The quality report measures bank distance from each river tile to the nearest
bridge or wadeable stream tile. The search takes eight-direction steps along
river tiles and their immediate banks and multiplies the step count by the
tile size. It reports the median, 90th percentile, and longest distance among
reachable samples, plus the share of river tiles on stretches without a crossing.
Use `dotnet run --project src/ProceduralWorld.Bench -c Release -- --quality-archive world.pworld`
to measure an existing archive.

`GameplayGenerationException` means a valid profile could not be satisfied by the
chosen terrain within bounded placement attempts. No partial world is returned and
the seed is never silently replaced. Invalid physical inputs fail before allocation.
The atlas keeps the last successfully drawn map and shows the rejection reason.

## Physical scale

`WorldGenerationOptions.Size` sets both physical dimensions and the square tile size.
Legacy recipes set the raster dimensions and use the profile's `WorldExtent` for
the longest map edge. Feature positions may change with resolution because rasterized
terrain, drainage, and candidate selection differ.

| Profile setting | Default | Meaning |
| --- | ---: | --- |
| `WorldExtent` | 1024 | Longest physical map edge |
| `PlayerRadius` | 0.35 | Circular actor radius used by occupancy checks |
| `MovementSpeed` | 7 | World units per second for route travel estimates |
| `MinimumRouteWidth` | 6 | Minimum clear width of a route corridor |
| `ArenaRadius` | 24 | Radius of the endgame court; intermediate courts derive smaller footprints |
| `ArenaExitWidth` | 8 | Required width at each arena entrance |
| `MinimumLandmarkDistance` | 80 | Minimum straight-line distance from landing to endgame, not a preferred trip length |
| `MaximumStarterDanger` | 0.16 | Upper danger bound in the constructed landing area |
| `RegionCount` | 12 | Target region count in the landing's connected land |
| `SitesPerRegion` | 3 | Maximum optional-site slots per region, 0-6; rarity and footprint checks may omit slots |
| `MinimumSiteSpacing` | 48 | Minimum center separation between optional sites in world units |
| `CoastalLandingCount` | 4 | Distributed landings with a regional loop and inward approaches; 3-8, or 0 for single-entry mode |

All floating values must be finite. Lengths and speed must be positive, routes must
fit the player diameter, exits must fit within the court, and region count is 1-64.
Starter danger is limited to 0-0.34. A gameplay tile must fit within the minimum
route width. Larger actors still need sufficient clearance on each tile.

The generator embeds the [shared game scale](../catalogue/gameplay-scale.json).
Travel estimates use the midpoint of the game's 4–10 units per second range.
The default road width uses one seventh of the camera depth with enough room
for the player and a passing bullet. The endgame court covers at least half
the camera depth plus half a road width and at least the combined enemy acquire
and fire ranges. Landing safe radii remain twice the road width. Travel estimates
exclude enemies, buffs, terrain speed modifiers, and player behavior.

## Construction and validation

1. For archipelagos, preserve a broad expedition island in physical map proportions.
   Smaller islands remain part of the surrounding geography.
2. Find up to six useful, spaced, short river crossings. Use the full curved-bank
   envelope, validate the entire footprint, and do not fill lakes or ocean. Initial
   spans support the broad planning width and join distinct travel components;
   redundant bridges are omitted. Place `RiverBridge` and `AncientRoad` terrain.
3. Compute conservative clearance and connected travel areas at the required radius,
   half the larger of route and exit widths. Select up to six separated coastal
   landings with wide staging areas, ranking their sufficiently distant, reachable
   court candidates by interior value. Broad primary routing is preferred but is
   not confused with the minimum required clearance. Player traversal uses player radius.
4. For each landing, rank reachable endgame sites by physical distance to the map
   center plus `(1 - danger) * WorldExtent * 0.5`, then try up to three spatially
   separated candidates. This replaces the old preference for a 144-unit trip and
   danger near 0.4. The destination favors dangerous interior land, not necessarily
   the exact center tile or absolute highest peak: water, ice, clearance, and
   connectivity still constrain placement. The court must fit its full footprint.
5. Prefer a primary route at planning radius `max(MinimumRouteWidth, ArenaExitWidth)
   * 1.5`, falling back to the required route radius when needed, using deterministic,
   danger-weighted A*. Exclude its corridor
   outside the shared landing and court interior when searching for the alternate.
   Size exclusions in physical units for both road width and entrance separation.
   Require distinct, sufficiently separated court entrances. A failed pair moves
   to the next candidate, not to a new seed. Try a route-directed bridge repair
   before abandoning a preferred interior court for an outer fallback. Flood from both route
   endpoints with the primary corridor excluded, and consider only river spans
   joining those components. Trial up to three ranked spans per pair, at the
   larger of route/exit width. Commit at most one extra crossing, only when the
   alternate path, entrance separation, and all three landmark placements succeed;
   roll back failed or cancelled
   trials. Lakes and ocean remain barriers.
6. Plan frontier and heartland landmarks at approximately 28% and 62% of the main
   road's physical travel distance, ending at the Meridian Heart. Jointly try up to
   three footprint scales, with up to three local radius choices per intermediate
   landmark. Check these placements before accepting the route pair or committing
   its repair bridge. Centers must stay separated, avoid protected crossing
   footprints, and have player/court clearance. Compact
   landmarks place their entrance anchors just outside their footprint so entrance
   spawn exclusions do not consume the encounter center.
7. Flatten and pave the three courts, lay causeways, and reserve the landing,
   approaches, actual bridge-and-bank footprints, and entrances against spawning. Court interiors remain
   available. Apply travel-based danger along road footprints and landmark areas.
8. When multiple landings are enabled, construct the loop-and-spoke network and its
   protected coastal pads. Ordinary network roads remain encounter-eligible. See
   [regional roads](road-network.md) for topology, clearance, and balance rules.
   Refresh slopes from final elevations, rebuild player traversal and connected
   regions, then validate every route step, every landmark's clearance and access,
   and entrance widths.
9. Place optional discoveries, public-event locations, and rare dungeon-entry
   anchors on clear, unreserved land within individual connected regions. Site
   paving changes only passable biome surfaces, not elevation, danger, or navigation.
10. Emit region-themed encounter records for non-safe progression landmarks and
   public-event sites, checking entire actor footprints against no-spawn areas.
11. Publish the immutable terrain and metadata only after these checks succeed.

The safe landing's danger is quantized downward to honor the configured cap.
Road danger interpolates from the landing's capped danger to the selected endgame's
existing danger using normalized travel distance raised to 1.35. The three landmark
targets follow this progression, with each court assigned its target. Zero terrain
difficulty stays zero. Terrain away from the constructed road/landmark footprints
still uses the radial/altitude field; there is not yet a region-wide encounter
budget or a guarantee of monotonic danger on every side path.

### Landmark templates

| Stage | Landmark | Terrain pattern |
| --- | --- | --- |
| Frontier | Wayfarer Gate | Road-aligned rectangular gatehouse apron with paired inlays |
| Heartland | Resonance Terraces | Clipped courtyard with transverse paving bands |
| Endgame | Meridian Heart | Circular court with concentric inlaid rings |

These are passable terrain recipes, not obstacle prefabs or live encounter logic.
Their `MeridianInlay` tiles provide readable floor patterns without introducing
projectile blockers. Intermediate landmarks lie on the primary route; the alternate
route provides a separate approach to the endgame and need not visit both stops.

Clearance is a conservative square-distance field: distance to the nearest blocked
tile center in the Chebyshev metric, minus half a tile. Its world-space value is a
lower bound on circular clearance to blocked tile bounds. It may reject a tight
diagonal opening a physics engine could traverse; it must not approve corner cutting.
`CanStep` checks the endpoints and both cardinal neighbors for diagonal movement.
The map boundary is blocked, not a clamp-to-walkable escape route.

The court is placed in an already spacious site and its floor is flattened.
This version does not excavate arbitrary mountain passes, reclaim large ocean areas,
reroute rivers around courts, or guarantee a usable layout for every valid profile.

## Metadata

- `Traversal` exposes clearance and player/radius-specific occupancy and step queries.
- `Regions` assigns contiguous regions only within the landing's connected component.
  Other land is deliberately unassigned, not implicitly linked by swimming or portals.
  Seeds are spaced, growth follows traversable land, and adjacency is symmetric.
- Regional identities reflect climate and terrain: Tidal Foundry, Glass Barrens,
  Rootbound Archive, or Highland Remnant. These are currently structural identities;
   distinct building families remain future work; encounter-family tags are available.
- `Routes` contains both ordered tile paths, physical lengths, and travel estimates.
- `RoadNetwork` adds the regional loop, coastal and inward routes, and graph nodes.
   `Landings`, `LandingAt`, and `CanPlayerSpawnAt` expose the distributed player starts;
   `Entry` remains the first landing and `CanSpawnAt` remains hostile spawn eligibility.
- `Landmark` is the endgame destination, retained as a convenient single-object query.
- `Landmarks` contains the ordered frontier, heartland, and endgame records. Each
   has a `Stage`, `Pattern`, `RouteDistance`, `TargetDanger`, center, radius, and two
   entrances. `LandmarkAt(x, y)` queries their reserved circular areas. Distances
   are measured along the main route, not straight lines from the landing.
- `Crossings` contains spans and their endpoints. Crossings outside the expedition
   component are optional terrain features, not mandatory objectives. `IsRouteRepair`
   distinguishes the optional, route-directed fallback crossing from initial spans.
- `ReservationAt` identifies roads, court, crossing, landing, and no-spawn space.
- `CanSpawnAt` is a static player-sized spawn-eligibility query. It is not an enemy
  placement system, runtime encounter controller, or arbitrary-sized creature test.
- `Quality` reports connected share over walkable land, clearances, regions, and
   crossings, plus `PlacementAttempts` and `RouteRepairCrossings`. Placement attempts
   count tested landing/court pairs across six landings and three courts each, at most 18;
   individual bridge trials do not increase that pair count. The report does not
   divide player-facing metrics by ocean area.
- `Quality` also exposes `ProgressionLandmarks`, `EndgameDanger`,
  `EndgameDistanceToCenter`, and `MainRouteLength`, so destination quality is
  measurable independently of route connectivity.
- `Sites` and `Encounters` expose optional regional content and static encounter
   blueprints; `SiteAt` and `EncounterAt` support map inspection. Their quality
   counters include site kinds, encounter locations, and validated spawn points.
   See [regional content](regional-content.md) for their contract and limits.

When placement fails, `GameplayGenerationException.Data` distinguishes
`PrimaryRouteFailures`, `AlternateRouteFailures`, and `EntranceSeparationFailures`.
The last counter also includes rejected intermediate-landmark fits.
Profiles without any valid landing fail before pairing and do not have those counters.

Movement blocking does not imply projectile blocking. There is not yet a projectile
collision layer, obstacle/decoration placement, enemy catalog, or bullet simulator.
These guarantees must be rechecked when those systems introduce new blockers.

Terrain tiles retain their compact layout. Published gameplay layers currently add
nine bytes per tile: two for clearance, four for connectivity, two for region IDs,
and one for reservations, plus sparse paths and feature records. Generation also
uses temporary connectivity/search arrays; previous previews and rendering buffers
add to browser memory. This is not a streaming or chunk-local generator.

Route cost/parent arrays and the priority queue are reused for all searches within
one generation, including bridge trials. Nothing is shared across generation jobs.
Corridor exclusion rasterization merges row intervals before inserting tiles,
avoiding duplicate work where adjacent route footprints overlap. Tests compare
the optimized mask exactly against naive square expansion and fresh/reused searches.

## Quality corpus

```powershell
dotnet test tests/ProceduralWorld.Core.Tests/ProceduralWorld.Core.Tests.csproj -c Release
dotnet run --project src/ProceduralWorld.Bench -c Release -- --gameplay --quick
dotnet run --project src/ProceduralWorld.Bench -c Release -- --gameplay --largest --quick
dotnet run --project src/ProceduralWorld.Bench -c Release -- --quality
```

Measured on Windows x64, .NET 10.0.8, using the layout v6 default profile, 512x320, seeds 0-99:

| Shape | Accepted | Connected land median | Endgame danger median | Center distance median / max |
| --- | ---: | ---: | ---: | ---: |
| Continent | 100/100 | 99.7% | 0.831 | 17.7 / 131.7 units |
| Island | 100/100 | 98.9% | 0.839 | 16.6 / 127.4 units |
| Archipelago | 100/100 | 90.1% | 0.831 | 16.6 / 112.6 units |

Every accepted world had three landmarks, at least 5 units of route clearance,
and 25 units of endgame arena clearance. Islands and continents all had crossings;
94/100 archipelagos did. These counts describe the original progression bridges,
excluding additional network bridge surfaces. Targeted main-route repairs were used
by 17 islands, 38 continents, and 23 archipelagos. All worlds also had four landings
and a complete regional circuit. These are generator-v7/layout-v6 measurements.

CI runs `--quality` over 100 seeds per shape. The command exits with an error if a
shape accepts fewer than 95% of seeds or an accepted world falls below the default
profile's route clearance, arena clearance, landing count, or three progression
landmarks. `--quality --quick` applies the same thresholds to seeds 0–9. These
thresholds cover the default profile and measured corpus. Bridge
repair is additionally tested on synthetic bottlenecks, including complete rollback
on rejection and cancellation; it should not be credited for naturally accepted maps.

The focused 4096x4096 benchmark reproduced playable worlds for seeds 1337 and 42,
each with twelve regions, six crossings, and three progression landmarks. The main
roads were 408.3 and 513.5 world units long; their endgame destinations were 41.3
and 11.6 units from the center, at danger 0.835 and 0.851. Higher resolution therefore
does not turn the progression spine back into a short side road. These measurements
use native Windows .NET 10 and are not browser performance or arbitrary-profile
guarantees. The `--largest` flag isolates this case without rerunning smaller sizes.

Watersheds add complete lake contours, lowered spill channels, catchment-fed rivers,
and passable shallow tributaries. They change both terrain and route choices.
See [watershed generation](watershed-generation.md) for their separate metadata,
physical scaling, measured cost, and limits.

## Atlas inspection

The default Roads view emphasizes coastal approaches, the regional circuit, inward
roads, and landing/junction markers. The road directory selects a segment; the
landing strip focuses a start and shows its region and travel time. Inspection
distinguishes player spawning from hostile spawning. See [regional roads](road-network.md).

The Gameplay view highlights the two approaches, all three patterned courts,
landing, and crossings. The progression strip shows each stage's target level,
travel distance, and travel time. The quality panel shows the endgame's danger
and center distance. Danger view can overlay roads and landmark markers; disable
**Roads and landmarks** to inspect the raw danger raster.
Regions shows contiguous identities and borders; Traversal distinguishes connected,
isolated, and blocked land; Clearance shows available room; Reservations shows
no-spawn and eligible land. Hover uses the same representative-tile sampling as the
renderer, including small features in overviews. Numeric climate views sample the
block origin rather than averaging.

The **Obstacles** view paints blocking footprints coral and the placement
keep-out area teal. Hover a tile to see its distance from protected clearance.
Overview pixels retain obstacle markers when a block spans several tiles.

Sites and Encounters views display off-road content, spawn candidates and arrival
exclusions. Selecting a site in the directory highlights its map footprint and
centers a detail view on it. The progression landmarks and entry coordinates are
also focus targets. Hover or tap
shows the site's kind and, where present, the encounter family, pattern tag, budget,
spawn count, and supported actor radius.

Fit modes show the whole map; 1x through 8x use full-resolution camera crops with
bounded RGBA buffers and a canvas no larger than 1400 pixels per edge. Dragging,
pointer-anchored wheel/double-click zoom, keyboard navigation, and responsive
resizing use the same frame transform as picking. Large worlds no longer silently
fall back to overview sampling when detail zoom is selected. See
[atlas navigation](../README.md#atlas-navigation) for controls and buffer limits.

Persistent bookmarks, a movement probe, authored buildings, runtime objectives,
and world archives remain follow-up work. Encounter metadata does not simulate
combat or guarantee balance for a target game client.
