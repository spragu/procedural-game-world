# Regional sites and encounter blueprints

The generator now places optional content beyond the main progression road. It
uses existing connected-region, clearance, and reservation data, so content does
not depend on guessing which terrain is reachable or safe to occupy.

These are static generator outputs. Dungeon entrances are placement anchors, not
generated dungeon instances. Public events are locations and encounter blueprints,
not running objectives. Family and attack-pattern fields are content-selection
tags; they do not implement enemy AI or projectile simulation.

## Controls and identity

`GameplayProfile.SitesPerRegion` defaults to 3 and supports 0-6. This is a maximum
slot budget, not a guaranteed count. Zero omits optional sites but retains the
three progression landmarks and their eligible encounter records.

`MinimumSiteSpacing` defaults to 48 world units and must be positive and finite.
Actual separation also accounts for both site radii and approach padding. A
spacing larger than a region may simply allow fewer sites.

Each region's slots cycle through discovery, public event, and dungeon entrance.
Dungeon slots pass an independent one-in-three seeded rarity check. Public events
require local danger of at least 0.16; dungeon anchors require at least 0.34.
Zero difficulty therefore produces discoveries but no hostile encounter records.

Optional placement uses a separate SplitMix64 stream derived from world seed,
region ID, and slot. Candidate locations use the existing bounded two-dimensional
grid and deterministic priority ordering. This stream does not change main-road
random choices. Site IDs are stable region/slot identifiers within a world, not
globally unique network IDs.

Generator version is 7, gameplay layout version is 6, and fingerprint format is 4.
The fingerprint includes the site budget and spacing along with terrain/options.
It is not yet a standalone serialized archive of all encounter metadata.

## Regional catalog

| Region | Discovery | Public event | Dungeon-entry anchor |
| --- | --- | --- | --- |
| Tidal Foundry | Tide Gauge | Floodgate Relay | Intake Vault |
| Glass Barrens | Prism Marker | Resonance Array | Fracture Vault |
| Rootbound Archive | Memory Plinth | Archive Convergence | Sealed Repository |
| Highland Remnant | Survey Beacon | Storm Observatory | Peak Vault |

Site radius derives from the configured arena radius: 0.18 for discoveries, 0.55
for events, and 0.25 for dungeon anchors. Minimum sizes are four player radii for
non-hostile sites and six player radii for public events.

The regional paving patterns differ: foundry channels, barrens diamonds, archive
squares, and observatory rings/cross-marks. All use passable court/inlay tiles.
They are terrain markers, not blocking prefabs. Paving preserves elevation,
climate, danger, and existing navigation; it does not flatten or excavate terrain.

## Placement guarantees

- The complete site footprint plus approach padding must lie in a single connected
  region, with sufficient clearance for the player beyond its boundary.
- No part of that footprint may intersect existing roads, courts, crossing
  reservations, the starting area, or any no-spawn tile. Checks include tile bounds,
  not only tile centers.
- Sites respect world-space spacing and do not overlap each other. Candidate failure
  omits that optional slot instead of moving a road or invalidating the main world.
- Discovery and dungeon-entry footprints are no-spawn areas. Public-event sites have
  two opposing protected arrival points and an eligible interior.
- No optional site is placed on disconnected islands or blocked water. Shallow
  streams are wadeable and can receive passable floor paving; stored flow remains.
  Connectivity is for the configured player radius, with no implicit swimming or teleport links.
- Optional content uses sparse records and one unused bit in the existing reservation
  layer. It does not add another map-sized array or object per tile.

The main route, progression landmarks, their danger, and their reserved footprints
are unchanged when only optional-site settings change. Sites may change the biome
distribution because passable floor markings replace a small amount of wilderness.

## Encounter metadata

Non-safe progression landmarks and public-event sites can emit a `WorldEncounter`:

- `Id`, source `SiteId` or `Stage`, `RegionId`, and `Name` identify its origin.
- `Family` and `Pattern` suggest region-appropriate content.
- `Tier` comes from the final terrain danger at the encounter center.
- `ThreatBudget` is `4 + round(danger * 20)`, an initial authoring budget rather
  than a monster count or measured combat balance.
- `Center`, `ClearRadius`, and `LeashRadius` describe the open area and suggested
  containment boundary. Leash behavior must be implemented by the eventual runtime.
- `ActorRadius` records the player-sized actor footprint used to validate spawns.
- `SpawnPoints` contains up to eight spaced, reachable candidates inside the area.
  Their entire actor footprints must avoid no-spawn tiles, including protected
  entrances. Sparse or constrained courts may produce fewer points.
- `Entrances` references protected approach positions. No hostile record is emitted
  for safe terrain or when no valid spawn point exists.

| Family | Pattern tag |
| --- | --- |
| Foundry constructs | Sweeping lanes |
| Prism wardens | Expanding rings |
| Archive sentinels | Rotating arcs |
| Storm wardens | Radial pulses |

Spawn candidates are not live entities and have no respawn schedule, loot table,
network ownership, or enemy stat sheet. The checks apply to `ActorRadius`; larger
creatures require new footprint validation. Projectile blocking remains separate
future work. `GameplayWorld.CanSpawnAt` is the coarse tile query; generated encounter
points additionally undergo full-footprint and same-region checks.

```csharp
WorldGenerationResult result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions
{
    Seed = 1337,
    Gameplay = new GameplayProfile { SitesPerRegion = 3, MinimumSiteSpacing = 48f },
});

GameplayWorld world = result.Gameplay!;
IReadOnlyList<WorldSite> sites = world.Sites;
IReadOnlyList<WorldEncounter> encounters = world.Encounters;
WorldSite? inspectedSite = world.SiteAt(100, 100);
WorldEncounter? inspectedEncounter = world.EncounterAt(100, 100);
```

The example uses the core World and World.Gameplay namespaces.

## Inspection and verification

The atlas's Sites view distinguishes discoveries, public events and dungeon anchors.
The site directory highlights a selected footprint and shows its region and position.
Encounters shows family-colored areas, light spawn-point markers, dark leash borders,
and protected approaches in red. The existing progression and raw terrain views remain.

```powershell
dotnet test tests/ProceduralWorld.Core.Tests/ProceduralWorld.Core.Tests.csproj -c Release
dotnet run --project src/ProceduralWorld.Bench -c Release -- --quality
dotnet run --project src/ProceduralWorld.Bench -c Release -- --gameplay --largest --quick
```

Measured on Windows x64, .NET 10.0.8, using the default profile at 512x320 and
seeds 0-99 for each shape:

| Shape | Accepted worlds | Optional sites median / min | Event sites median | Dungeon anchors median | Encounters median |
| --- | ---: | ---: | ---: | ---: | ---: |
| Island | 100/100 | 24 / 19 | 8 | 3 | 11 |
| Continent | 100/100 | 25 / 21 | 10 | 3 | 13 |
| Archipelago | 100/100 | 18.5 / 15 | 4 | 2 | 7 |

All retained their three progression landmarks and inward endgame placement. These
are corpus measurements, not guaranteed counts for arbitrary seeds or profiles.
The generator-v7 4096x4096 benchmark repeated seeds 1337 and 42 with 28/26 sites and
14/15 encounter locations; the endgame destinations were 41.3/11.6 world units from
center. Native generation was about 18.0/19.1 seconds, with roughly 1830/1828 MiB
total managed allocation. Allocation is not peak memory, and native timing is not
browser timing. All worlds also had four coastal landings and twelve network roads.
See [regional roads](road-network.md) for their placement and reservation rules.

Tests cover full-footprint conflicts, region boundaries, spacing, protected arrivals,
safe-world behavior, independent seeded replay, serial/parallel content equality,
regional floor patterns, and consistent rendering/picking. The next content work is
authored encounters and objective chains, followed by target-engine combat playtests;
the generator should not claim combat fairness from geometry checks alone.