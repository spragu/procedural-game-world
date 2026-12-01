# Coastal landings and regional roads

Generator 7, gameplay layout 6, and fingerprint format 4 add a loop-and-spoke road
network. The default playable world has four coastal landings, a regional circuit,
and an inward approach from each regional junction. The original main road, alternate
approach, and three progression landmarks remain available.

## Layout

The circuit follows terrain around the endgame court instead of forming a perfect
circle. It is a closed, traversable cycle with no repeated interior centerline tiles
or crossing diagonal steps, and it winds once around the core. Its centerline stays
outside the endgame radius plus two road widths. Players can travel between regional
junctions around the core or turn inward toward greater danger.

Landings are distributed into angular sectors around the core and remain on the
connected expedition landmass. Their centers are within `WorldExtent * 0.125` of
boundary-connected ocean, with enough dry clearance for the entire safe pad and
player radius. They are coastal staging areas, not a guarantee of a particular
beach biome or a landing on every disconnected island. Archipelago generation reserves
more expedition land when multiple landings are requested.

Each landing connects to a regional junction; junctions connect around the circuit
and inward to the core. Terrain can make inward roads merge. The graph describes
the designed connections, not every geometric intersection between roads or every
possible shortcut across open land.

The planner tries five circuit scales and three rotations, then retries with
wider search corridors if roads need room to detour upstream. Routes prefer dry
land and can add short river bridges. Lakes, ocean, and glaciers block the search.
The search treats each potential bridge as a straight crossing from bank to bank
and measures the river run against the 16-world-unit limit. After construction,
all network steps must pass clearance and no-corner-cut checks at road half-width
plus player radius. Every accepted layout contains a valid circuit for its seed.

Main progression bridges favor wide approaches. A narrower bridge can connect
additional land if it meets the required route clearance and the same span limit.

## Settings and identity

`GameplayProfile.CoastalLandingCount` defaults to 4 and supports 3-8, or 0 for the
original single-entry layout. More landings increase network density and placement
requirements; the default four-landing corpus does not guarantee acceptance for
every count or custom profile. Compact synthetic profiles can explicitly use zero.

The count is included in the world fingerprint. Earlier seed layouts are not kept
compatible. Optional-site density and spacing do not change the road network because
the network is constructed before optional content.

## Safety and difficulty

Landing pads are marked `Starter | NoSpawn`, capped at `MaximumStarterDanger`, and
kept clear of progression courts. The safe pad radius is twice `MinimumRouteWidth`.
`NoSpawn` excludes hostile spawning; it does not mean players cannot spawn there.

Ordinary network roads carry `NetworkRoad` reservations but do not automatically
receive `NoSpawn`. They remain encounter-eligible where player clearance and region
membership allow it. Existing protected main approaches, court entrances, bridge
tiles, and landing pads retain their exclusions. Optional sites avoid road reservations.

Coastal roads grade from starter danger toward the junction's moderate target;
inward approaches grade toward the existing core danger. The circuit connects the
junction targets. Existing landmark and primary-road danger is preserved where
surfaces overlap. This is a static difficulty layout, not guaranteed monotonic
difficulty at every geometric road intersection or a combat-balance simulation.
Zero configured danger remains zero.

The ratio of longest to shortest designated landing-to-junction-to-core travel time
must not exceed 3. That is a placement bound, not a claim of tightly balanced MMO
starting routes. Travel estimates ignore enemies, terrain speed modifiers, and
shortcuts through other roads or wilderness.

## API

```csharp
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Gameplay;

var result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
{
    Gameplay = new GameplayProfile { CoastalLandingCount = 4 },
});
GameplayWorld world = result.Gameplay!;
WorldLanding landing = world.Landings[0];
bool playerSpawnAllowed = world.CanPlayerSpawnAt(landing.Center.X, landing.Center.Y);
bool enemySpawnAllowed = world.CanSpawnAt(landing.Center.X, landing.Center.Y);
WorldRoadNetwork network = world.RoadNetwork!;
IReadOnlyList<WorldRoad> roads = network.Roads;
WorldRoute circuit = network.RegionalLoop;
```

- `Landings` contains IDs, names, safe centers/radii, region IDs, graph node IDs,
  and designated approach travel times. `LandingAt` locates a landing pad.
- `CanPlayerSpawnAt` checks a point lies inside a landing's actor-safe interior and
  has player clearance. `CanSpawnAt` retains its hostile spawn-eligibility meaning.
- `RoadNetwork.Nodes` identifies landing, regional-junction, and core nodes.
- `RoadNetwork.Roads` contains typed edges with endpoint node IDs and complete tile
  paths, lengths, and travel times. Four landings produce twelve designed edges.
- `RoadNetwork.RegionalLoop` is the ordered closed circuit, not just a list of
  loosely related road segments. `ApproachTravelRatio` exposes the balance bound.
- `Entry` remains the first landing, and `Routes` remains the two original progression
  approaches for existing callers. `RoadNetwork` is null in single-entry mode;
  `Landings` still contains that one usable start.
- `Quality` includes landing count, network-road count, circuit length, and approach
  ratio. Existing crossing counts refer to the original progression bridge records;
  network bridge surfaces are additionally visible in terrain and protected reservations.

IDs are deterministic within a generated world, not globally unique network IDs.
This output does not implement player allocation, population balancing, respawns,
network ownership, or dynamic road encounters.

## Atlas

Roads is the default inspection view. Gold coastal roads connect green landing
markers to junctions; the regional circuit is teal and inward roads are pink.
The road directory highlights a segment and focuses its midpoint. Landing buttons
focus each safe start and show its region and designated travel time to the core.
Hover or tap distinguishes player-spawn eligibility from enemy-spawn eligibility.

Gameplay also shows network paving, and Danger can overlay its roads. The existing
pan/zoom camera keeps the road overlay bounded to the displayed viewport.

## Verification

Windows x64 / .NET 10.0.8, default four-landing profile, 512x320, seeds 0-99:

| Shape | Accepted | Minimum landings | Shortest circuit | Maximum approach ratio |
| --- | ---: | ---: | ---: | ---: |
| Island | 100/100 | 4 | 784.5 units | 2.82 |
| Continent | 100/100 | 4 | 635.7 units | 2.95 |
| Archipelago | 100/100 | 4 | 572.5 units | 2.99 |

All retained three progression landmarks and passed route, arena, and spawn checks.
These measurements cover this corpus, not every seed, extent, or landing count.

Repeated 4096x4096 native builds, two measured runs after warm-up:

| Seed | Generation | Total allocated | Circuit length | Approach ratio | Endgame danger | Center distance |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1337 | 18.0 s | 1830 MiB | 1639.3 units | 1.37 | 0.835 | 41.3 units |
| 42 | 19.1 s | 1828 MiB | 1567.8 units | 1.17 | 0.851 | 11.6 units |

Both had four landings and twelve network roads, with repeatable fingerprints.
Allocated bytes include discarded scratch and all workers; they are not peak or
retained memory. Native timings are not browser timings. Large-world watershed
generation remains expensive, and smaller presets are preferable on constrained devices.

Independent Playwright checks in Edge 152 verified desktop and 390px/320px mobile
layouts, all four player-safe landing centers, road highlighting, single-entry
switching, and exact network-directory replay after restoration. The 512x320 default
generated in about 2.7 seconds; the 4096x4096 seed-1337 world took 152.5 seconds,
including about 75.7 seconds in gameplay construction and 72.8 seconds in hydrology.
These are single browser observations, not medians or a cross-runtime performance
guarantee. The full large-map preview and subsequent landing inspection passed.

The toolbar reserves stable status space so switching between drawing and ready
messages cannot trigger a viewport resize/redraw loop during heavier renders.
