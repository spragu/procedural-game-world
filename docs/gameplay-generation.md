# Gameplay-first generation

Gameplay construction is part of the world generator, not an overlay-only analysis.
It can change landmass structure, lay stone crossings and causeways, flatten a
landmark court, and make the landing safe. Older seed layouts are not a compatibility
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
```

The default atlas requests a gameplay profile. Set `Gameplay = null` in the core
or uncheck **Construct playable world** in the atlas for terrain-only generation.
The profile and layout version are included in the world fingerprint. Generator
version and fingerprint format are 2; the initial gameplay layout version is 1.

`GameplayGenerationException` means a valid profile could not be satisfied by the
chosen terrain within bounded placement attempts. No partial world is returned and
the seed is never silently replaced. Invalid physical inputs fail before allocation.
The atlas keeps the last successfully drawn map and shows the rejection reason.

## Physical scale

`WorldExtent` is the length of the longest map edge in world units. Tiles are square;
the shorter physical edge follows the raster aspect ratio. Doubling resolution does
not double travel distances, player size, or arena size. Feature positions may change
with resolution because rasterized terrain, drainage, and candidate selection differ.

| Profile setting | Default | Meaning |
| --- | ---: | --- |
| `WorldExtent` | 1024 | Longest physical map edge |
| `PlayerRadius` | 1 | Circular actor radius used by occupancy checks |
| `MovementSpeed` | 6 | World units per second for route travel estimates |
| `MinimumRouteWidth` | 6 | Minimum clear width of a route corridor |
| `ArenaRadius` | 24 | Radius of the landmark court |
| `ArenaExitWidth` | 8 | Required width at each arena entrance |
| `MinimumLandmarkDistance` | 80 | Minimum straight-line distance from landing to court |
| `MaximumStarterDanger` | 0.16 | Upper danger bound in the constructed landing area |
| `RegionCount` | 12 | Target region count in the landing's connected land |

All floating values must be finite. Lengths and speed must be positive, routes must
fit the player diameter, exits must fit within the court, and region count is 1-64.
Starter danger is limited to 0-0.34. A gameplay cell cannot be larger than the player
diameter; a 16x16 terrain preview therefore needs a much smaller physical profile.

The initial dimensions are authoring defaults, not calibrated MMORPG balance.
Travel times ignore enemies, buffs, terrain speed modifiers, and player behavior.

## Construction and validation

1. For archipelagos, preserve a broad expedition island in physical map proportions.
   Smaller islands remain part of the surrounding geography.
2. Find up to six spaced, short river-crossing sites. Validate banks and the entire
   footprint; do not fill lakes or ocean. Place `RiverBridge` and `AncientRoad` terrain.
3. Compute conservative clearance and connected land at route width. Select up to
   three separated coastal landings with wide staging areas, prioritizing large
   connected components.
4. For each landing, rank reachable court sites and try up to three spatially separated candidates.
   The court and its approaches must fit the configured clearance, not merely be
   reachable by a point-sized actor.
5. Find a primary route with deterministic, danger-weighted A*. Exclude its corridor
   outside the shared landing and court interior when searching for the alternate.
   Size exclusions in physical units for both road width and entrance separation.
   Require distinct, sufficiently separated court entrances. A failed pair moves
   to the next candidate, not to a new seed.
6. Flatten and pave the court, lay causeways, and reserve the landing, approaches,
   crossings, and entrances against spawning. Court interior remains available.
7. Refresh slopes from final elevations, rebuild player traversal and connected
   regions, then validate every route step, final court clearance, and exit width.
8. Publish the immutable terrain and metadata only after these checks succeed.

The safe landing's danger is quantized downward to honor the configured cap.
Region/progression-wide difficulty reshaping is not implemented yet; outside this
landing the existing radial/altitude danger field still applies.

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
  distinct building families and encounter catalogs are future work.
- `Routes` contains both ordered tile paths, physical lengths, and travel estimates.
- `Landmark` contains the court center, clear radius, and two entrances.
- `Crossings` contains spans and their endpoints. Crossings outside the expedition
  component are optional terrain features, not mandatory objectives.
- `ReservationAt` identifies roads, court, crossing, landing, and no-spawn space.
- `CanSpawnAt` is a static player-sized spawn-eligibility query. It is not an enemy
  placement system, runtime encounter controller, or arbitrary-sized creature test.
- `Quality` reports connected share over walkable land, clearances, regions, and
  crossings. It does not divide player-facing metrics by ocean area.

Movement blocking does not imply projectile blocking. There is not yet a projectile
collision layer, obstacle/decoration placement, enemy catalog, or bullet simulator.
These guarantees must be rechecked when those systems introduce new blockers.

Terrain tiles retain their compact layout. Published gameplay layers currently add
nine bytes per tile: two for clearance, four for connectivity, two for region IDs,
and one for reservations, plus sparse paths and feature records. Generation also
uses temporary connectivity/search arrays; previous previews and rendering buffers
add to browser memory. This is not a streaming or chunk-local generator.

## Quality corpus

```powershell
dotnet test tests/ProceduralWorld.Core.Tests/ProceduralWorld.Core.Tests.csproj -c Release
dotnet run --project src/ProceduralWorld.Bench -c Release -- --gameplay --quick
dotnet run --project src/ProceduralWorld.Bench -c Release -- --gameplay --largest --quick
dotnet run --project src/ProceduralWorld.Bench -c Release -- --quality
```

Measured on Windows x64, .NET 10.0.8, using the default profile, 512x320, seeds 0-99:

| Shape | Accepted | Median connected walkable land | Accepted worlds with crossings |
| --- | ---: | ---: | ---: |
| Continent | 100/100 | 99.6% | 100/100 |
| Island | 100/100 | 98.8% | 100/100 |
| Archipelago | 92/100 | 78.7% | 92/92 |

Every accepted world had at least 5 units of route clearance and 29 units of arena
clearance. Rejections were failed independent-approach placement, not accepted
broken worlds. The quality command reports measurements and exits successfully when
the measurement completes; it is not an automatic release-acceptance gate.

Archipelago construction is experimental and does not meet the proposed 95%
acceptance target. Joint landing/court selection is implemented, but difficult
island connections still need route-graph planning and targeted extra crossings,
not seed rerolls or reduced clearance guarantees. A broader radius/extent/seed
matrix and actual combat playtesting are still needed.

The focused 4096x4096 benchmark reproduced playable worlds for seeds 1337 and 42,
each with twelve regions and six crossings. Native generation medians were about
12.3 s and 7.2 s, with total managed allocations of about 1422 MiB and 1095 MiB.
These allocation totals include discarded search attempts and are not peak memory.
Large-map route search and allocation reuse need further optimization; these are
not browser performance or memory guarantees. The `--largest` flag isolates this
case without rerunning smaller map sizes.

## Atlas inspection

The Gameplay view highlights the two approaches, court, landing, and crossings.
Regions shows contiguous identities and borders; Traversal distinguishes connected,
isolated, and blocked land; Clearance shows available room; Reservations shows
no-spawn and eligible land. Hover uses the same representative-tile sampling as the
renderer, including small features in overviews. Numeric climate views sample the
block origin rather than averaging.

The current full-map zoom limits remain. True camera-based crops, persistent
bookmarks, a movement probe, detailed landmark templates, and world archives are
follow-up work, not implemented features of this slice.