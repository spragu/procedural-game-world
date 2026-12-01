# Procedural world generator: review and roadmap

Reviewed 2026-12-01. Covers `procedural-game-world` (branch `ai-noise-based-opus5`, commit `ed0bb63` plus the
uncommitted working tree) and how `BulletHellGame` (branch `ai/production-and-nodes`, commit `35ead7cf` plus its
working tree) consumes the output.

Your decisions on the open questions were recorded the same day, in two rounds, in [section 10](#10-decisions).
Sections 3 to 9 carry a note wherever a decision changes them.

Each finding carries one of three labels:

- **Measured**: I ran it. Measurements used a throwaway probe built outside both repositories, against the current
  generator code and the archive the game ships (`GameData/Worlds/elderglen-expanse.pworld`). Three of them
  call the game's own code from an existing build of it; [11.1](#111-what-was-measured-and-how) says which.
- **Read**: taken from code or documentation, not executed.
- **Unverified**: follows from the code, but needs a check in the running game.

Nothing in either repository was changed apart from adding this file. Paths under `src/` and `docs/` are in this
repository; paths introduced as "game repo" are in `BulletHellGame`.

## Contents

1. [Summary](#1-summary)
2. [What the game uses today](#2-what-the-game-uses-today)
3. [Tile size and physical scale](#3-tile-size-and-physical-scale)
4. [What limits how interesting the maps are](#4-what-limits-how-interesting-the-maps-are)
5. [Procedural obstacle placement](#5-procedural-obstacle-placement)
6. [Archive and integration contract](#6-archive-and-integration-contract)
7. [Engineering: modernizing and future-proofing](#7-engineering-modernizing-and-future-proofing)
8. [World management features](#8-world-management-features)
9. [Feature backlog and roadmap](#9-feature-backlog-and-roadmap)
10. [Decisions](#10-decisions)
11. [Appendix: measurements and limits](#11-appendix-measurements-and-limits)

## 1. Summary

The generator is a solid macro world builder. Terrain, climate, watersheds, roads and landmarks are deterministic,
validated instead of re-rolled, and backed by a broad test suite. One thing I expected to fail held up: the
browser build and the native build produce byte-identical worlds.

The limits are elsewhere. The map has no structure at the scale a fight happens at, the game uses a small part of
what the generator produces, and the two projects disagree about what a tile is.

| # | Finding | Evidence | Section |
| --- | --- | --- | --- |
| 1 | In the game, a generated world has no blocking terrain. The generator's only blockers are water, the game treats all water as walkable, and the shipped map has zero impassable land tiles. The only obstacles are three hand-added landmark pads. | Measured, Read | [2](#2-what-the-game-uses-today), [4.3](#43-terrain-never-blocks-movement) |
| 2 | The game reads biome, danger, elevation and the landing positions. The gameplay layer, regions, sites, encounters, road graph and hydrology are not read; the game builds its own parcels and spawn cells. | Read | [2](#2-what-the-game-uses-today) |
| 3 | Three tile sizes are in play. The shipped outworld uses 0.5 units; dungeons, hubs and arenas use 2. Server streaming and enemy limits are counted in tiles, so they span 10 world units on the outworld and 40 in a dungeon, while the camera always shows 42. | Read, Unverified in play | [3](#3-tile-size-and-physical-scale) |
| 4 | The 0.5-unit tile costs 16 times the data of a 2-unit tile: 192 MiB of server memory per loaded world and 22 bytes per tile on the wire. | Measured | [3.3](#33-what-the-tile-size-costs) |
| 5 | The world is physically small: about 125 screens of playable land, and 33 to 83 seconds from a landing to the endgame court. | Measured | [3.7](#37-world-size) |
| 6 | The same recipe gives a different world at each resolution. Beaches are 4 units deep at 512 tiles and 1 unit deep at 2048; rocky shore disappears. | Measured | [4.1](#41-the-recipe-is-not-resolution-independent) |
| 7 | Biome variety is narrower than the catalogue. Grassland is 35 to 41% of land in every world; desert, glacier and rainforest never appear; the endgame Blightlands is under 0.5% of land in 99 of 120 worlds, because at the default difficulty strength no land can reach its threshold. | Measured | [4.2](#42-biome-variety-is-narrower-than-the-catalogue) |
| 8 | Rule-driven obstacle placement is cheap and safe. A prototype on the shipped map placed 1,910 obstacles in 0.3 s including validation, with no tile cut off and no road, landing, site or spawn point touched. | Measured | [5](#5-procedural-obstacle-placement) |
| 9 | The archive can be 62% smaller without losing data. Its content hash differs between browser and native exports, is never checked on read, and the reference reader accepts incomplete and edited archives. | Measured | [6](#6-archive-and-integration-contract) |
| 10 | Physical feature sizes follow the raster, not world units. At 2 units per tile the generator accepts 20 of 20 continents at 1024 and 2048 units but 5 of 20 at 4096, where rivers come out 16 units wide against a 16-unit bridge limit. Found while checking the decided scale. | Measured | [4.1](#41-the-recipe-is-not-resolution-independent), [10.1](#101-what-the-checks-found) |
| 11 | The game's world registry, which staged releases and land ownership use, cannot take a generated world today. Its reader stops at 262,144 tiles, and its parcel rule rejected all ten 512 x 512 continents tried because rivers and inlets split the plots. The game's fixed-outworld path accepted every one, including the decided 2048 x 2048 world. Found while recording the decision to release that world through the registry. | Measured, Read | [10.1](#101-what-the-checks-found), [10.2](#102-work-each-decision-requires) |

What to do first, in order. Items 1, 4, 5 and 6 reflect the decisions in [section 10](#10-decisions).

1. Make world size and tile size explicit inputs, and size rivers and bridge limits in world units ([3.6](#36-recommendation), [4.1](#41-the-recipe-is-not-resolution-independent)). The decided target, 4096 units at 2 units per tile, cannot be generated reliably until this is done.
2. Fix resolution dependence, the danger-biome thresholds and climate calibration before generating another world ([4.1](#41-the-recipe-is-not-resolution-independent), [4.2](#42-biome-variety-is-narrower-than-the-catalogue)). All three are small changes and every later world benefits.
3. Harden the archive: deterministic bytes, verified hash, strict reader ([6](#6-archive-and-integration-contract)). It is small, and it protects every world pinned afterwards.
4. Ship obstacles as an additive archive layer, baked by the generator ([5](#5-procedural-obstacle-placement)).
5. Apply the decided contract with the game: deep water blocks walking, rehearsed first on Elderglen with a repackaged archive; sight limits in world units with a 20-tile cap; biome ids by name ([4.3](#43-terrain-never-blocks-movement), [6.5](#65-proposed-schema-version-2), [10.2](#102-work-each-decision-requires)).
6. In the game, make the world registry able to hold a generated world of the decided size: reader limits, parcel preparation that accepts natural terrain, and a stored geometry artifact ([10.1](#101-what-the-checks-found), [10.2](#102-work-each-decision-requires)). It can run alongside items 1 to 5, and the next outworld cannot be released or owned until it is done.
7. Then the larger features: cliffs, layout archetypes, world tooling ([9](#9-feature-backlog-and-roadmap)).

## 2. What the game uses today

**Read**, from the game repo: `BulletHellCore/Game/World/Archive/PworldArchiveReader.cs`,
`BulletHellCore/Game/World/Tile/Biomes.cs`, `BulletHellBackend.Contracts/Content/WorldRegistryContent.cs`,
`BulletHellServer/FixedOutworldGeometry.cs`, `BulletHellServer/Enemies/SpawnDirector.cs`.

| Generator output | In the archive | Used by the game |
| --- | --- | --- |
| Biome per tile | `terrain.bin` byte 0 | Yes. Mapped as generator ordinal + 1, because the game enum starts with `Unknown`. |
| Danger per tile | `terrain.bin` byte 4 | Yes. Drives danger tiers and spawn bands. |
| Elevation | `terrain.bin` bytes 5-6 | High byte only, for minimap shading. Ground is rendered flat. |
| Temperature, moisture, river flow, shore distance, slope | `terrain.bin`, 7 of 11 bytes | No. Slope is read into a local and discarded. |
| Clearance, connected area, region id, reservations | `gameplay.bin`, 9 bytes per tile | No. The entry is never opened. |
| Entry and coastal landings | `metadata/gameplay.json` | Yes, as player spawn points. |
| Roads | Biome tiles | Only as `AncientRoad` and `RiverBridge` tiles, which move 15% faster. |
| Routes, road graph, landmarks, sites, encounters, regions, crossings, quality | `metadata/gameplay.json` | No. Landmark and site stamping exists but is commented out. |
| Headwaters, lakes, confluences | `metadata/hydrology.json` | No. |
| Landmark pads | `metadata/landmark-pads.json` | Yes, but this entry is not produced by the generator. It was added to the zip by hand. |

Two consequences follow.

**The world is one open plane.** The game's biome table marks every water biome as passable with a speed
multiplier of 0.35 to 0.75, and glacier as passable. The generator's work on river crossings, bridge repairs,
connected-land percentage and two independent approaches therefore has no effect in play: a player can wade
straight across.

**The game rebuilds what the generator already knows.** Parcels come from a jittered-grid Voronoi diagram over
usable tiles, not from the generator's regions. Spawns come from the director's own cell grid plus biome and danger,
not from sites or encounter records. Bosses come from operator records. This is not wrong, but it means most of
the generator's gameplay metadata currently has no consumer, and new generator features need a deliberate
hand-off to matter.

## 3. Tile size and physical scale

### 3.1 Three different tiles

| Meaning | Size in world units | Where it is defined |
| --- | --- | --- |
| Generator raster cell | `WorldExtent / max(Width, Height)`. With the default extent of 1024 the presets give 2.0, 1.0, 0.5 and 0.25 for 512, 1024, 2048 and 4096. | [GameplayProfile.cs](../src/ProceduralWorld.Core/World/Gameplay/GameplayProfile.cs) |
| Game reference tile | 2.0. Dungeons, hubs, arenas and the combat simulator all construct `TileWorld` with size 2 (the private vault uses 1). Ordinary map imports, which are what the world registry accepts, require a tile of at least 1.5 and at most 262,144 tiles. | Game repo: `GameplayView.ReferenceTileSize`, `WorldMapValidation.Read` |
| Shipped outworld tile | 0.5. Elderglen is 2048 x 2048 tiles over 1024 x 1024 units, admitted through a separate validator path that allows up to 2048 x 2048 tiles down to 0.5. | Game repo: `WorldMapValidation.ReadFixedOutworld` |

### 3.2 How 0.5 probably happened

The atlas offers map-size presets and a separate **World extent** field. Picking "2048 x 2048 - Large" changes
the resolution and leaves the extent at 1024, so the tile shrinks instead of the world growing. Tile size is shown
only after generation. Whether or not 0.5 was intended, the tool makes it the path of least resistance, and the
export plan's own reference world (512 x 320 at 2.0 units per tile) used the game's convention.

### 3.3 What the tile size costs

**Measured.** Memory per tile comes from allocating a `TileWorld` with the game's own `BulletHellCore.dll`; wire
size from `NetTile.WriteNetData`. The screen is the reference camera at 16:9: 74.7 x 42 world units.

| | 0.5 (shipped) | 1.0 | 2.0 (game reference) |
| --- | ---: | ---: | ---: |
| Tiles on one screen | 149 x 84, about 12,500 | 75 x 42, about 3,100 | 37 x 21, about 780 |
| Player body (0.7 units wide) in tiles | 1.4 | 0.7 | 0.35 |
| Tiles in a 1024-unit world | 4.19 million | 1.05 million | 0.26 million |
| Server memory for that world, at 47.9 bytes per tile | 192 MiB | 48 MiB | 12 MiB |
| Tiles in a 4096-unit world | 67.1 million | 16.8 million | 4.19 million |
| Server memory for that world | 3.0 GiB | 767 MiB | 192 MiB |
| Wire bytes to reveal one screen, at 22 bytes per tile | about 275 kB | about 69 kB | about 17 kB |
| Distance covered by the 20-tile streaming and enemy cap | 10 units | 20 units | 40 units |

### 3.4 Consequences in the game

**Read; unverified in play.** I did not run the game. If Elderglen already looks right to you, something outside
the files I read compensates and I would like to know what.

- The camera is defined in world units. `GameplayView.Lens` uses `DepthTiles * ReferenceTileSize`, which is
  21 x 2 = 42 units of ground depth, and its comment says it is independent of the map's grid.
- The server limits are defined in tiles. `ServerWorld.EnemyDisclosureDistance` is
  `StreamingRadiusTiles * TileWorld.TileSize`, and `PlayerFogState.DiscoverVisibleTiles` uses the same 20-tile
  radius. The backend README states "Terrain streams within 20 map tiles" and a "hard 20-map-tile cap" on enemy
  snapshots, updates and new shots.
- On a 2-unit map that cap is 40 units, which covers the 21 units from the player to the top of the screen. On
  Elderglen it is 10 units, under half that distance. Terrain should be revealed, and enemies disclosed, in a
  bubble 20 units across inside a view that is 42 units deep and about 75 wide.
- `SPAWN_DIRECTOR.md` says monsters acquire targets within 14 world units and fire within 10. Those are world
  units; the disclosure cap is tiles. On Elderglen the two no longer line up.
- The client enables outworld ground materials only when the map is exactly 2048 x 2048 with a tile of 0.5
  (`TileWorldRenderer.OnMapInfoReceived`). An outworld of any other size or tile would not get them.
- Parcel size (`TargetPlotArea = 15625` tiles), the spawn director's `CellSizeTiles` and the actor interest radius
  (default 96 tiles) are also counted in tiles, so they shrink by the same factor of four.

**Decided** ([section 10](#10-decisions)): this radius is not intended. The limits move to world units in the game
with a per-map cap of 20 tiles, so the next outworld gets the full 40 units and Elderglen keeps its 10.

### 3.5 Industry norms

Figures for other games are quoted from memory and are meant as orders of magnitude.

- **Tiles per screen.** Top-down action games show roughly 14 to 30 tiles on the long screen axis: *A Link to the
  Past* 16 x 14, a *Binding of Isaac* room 13 x 7, *Nuclear Throne* 20 x 15, *Enter the Gungeon* about 30 x 17,
  *Realm of the Mad God* about 15 across. With this game's camera, a 2-unit tile gives 30 x 21 at the game's
  reference aspect and 37 x 21 at 16:9, the top of that range. A 0.5-unit tile gives 149 x 84, which is the
  density of a digging sandbox such as *Terraria* (120 x 67 at 1080p), where every tile is individually edited.
- **One tile is about one body.** A walkable cell is normally one to three times the width of the actor that
  walks on it. Obstacles, doors and corridors are then whole numbers of tiles.
- **One grid cell is one unit, and chunks are powers of two.** Engines default to a cell size of one unit;
  *Minecraft* uses 16-wide chunks and *Factorio* 32.
- **Finer than a third of the actor radius is wasted.** Navigation-mesh builders voxelize at a third to a half of
  the agent radius; Unity's default is three voxels per radius. For a 0.35 radius that floor is about 0.12 units,
  so 0.5 is not too fine to be useful, only too fine to be cheap.
- **Simulation grid, gameplay grid and presentation are separate.** Large-world generators compute climate and
  layout on a coarse grid and derive gameplay tiles from it per chunk, then let the renderer add detail. The game
  already does the last step: its blend maps sample four times per tile.

### 3.6 Recommendation

**Decided** ([section 10](#10-decisions)): the next outworld uses 2-unit tiles and is 4096 units on its long edge.
Items 1, 2 and 4 below are now commitments, and item 4 is amended by the cap.

1. **Make tile size an explicit input.** Specify the world size in units and the tile size; derive the raster.
   Apply this to `WorldGenerationOptions`, the atlas, the export command and the manifest. A preset should read
   "4096 units at 2 units per tile", not "2048 x 2048".
2. **Use the game's 2-unit tile for the next outworld, and grow the world instead of shrinking the tile.**
   2048 x 2048 tiles at 2 units is a 4096 x 4096-unit world: the same tile count, memory and archive class as
   Elderglen, sixteen times the area, inside the validator's existing limits, and every tile-counted server
   constant then behaves as it does in a dungeon, without a code change. It also puts 30 to 37 by 21 tiles on
   screen, in line with the genre. Today's generator accepts that size for only 5 of 20 continents; rivers must
   be sized in world units first ([10.1](#101-what-the-checks-found)).
3. **Keep 1.0 as the fallback** if playtests show that 2-unit cover and coastlines are too coarse. It needs
   item 4 first and costs four times the tiles for the same world.
4. **In the game, express streaming, disclosure, interest, parcel and spawn-cell sizes in world units** and
   convert to tiles per map, capped at 20 tiles. This is game-repo work, and it is what makes any tile size behave
   the same. The cap exists because the full 40 units on Elderglen's small tiles costs about 33 ms per sight pass
   ([10.1](#101-what-the-checks-found)), so Elderglen keeps its 10-unit bubble. Elderglen itself is pinned by
   hash and stays at 0.5.
5. **If finer visual boundaries are the reason for 0.5, add a presentation layer instead.** A surface-id layer at
   four samples per gameplay tile can feed the client's blend baker directly while collision, streaming and
   memory stay at gameplay resolution.
6. **Relax the generator's cell rule.** `GameplayProfile.GetScale` rejects any tile larger than twice the player
   radius. With the game's real radius of 0.35 that forbids every tile above 0.7, including the game's standard
   2.0; I confirmed that radii of 0.5 and 0.35 are rejected at 2 units per tile. The clearance model works for
   larger tiles; tie the rule to route width instead.
7. **Show true scale in the atlas.** Draw the game's camera rectangle and player body at the cursor. Most scale
   questions in this section answer themselves once that is visible.

### 3.7 World size

**Measured.** The first row is the shipped map. The other measured rows are medians over the accepted continents
from seeds 0 to 19, with the default profile.

| World | Tiles | Accepted today | Playable area in screens | Landing to endgame at 10 to 4 units/s | Server memory |
| --- | --- | --- | ---: | --- | ---: |
| 1024 units at 0.5 (Elderglen) | 2048 x 2048 | Shipped | 125 | 33 to 83 s (332 units) | 192 MiB |
| 1024 units at 2.0 | 512 x 512 | 20 of 20 | 137 | 49 to 122 s (486 units) | 12 MiB |
| 2048 units at 2.0 | 1024 x 1024 | 20 of 20 | 535 | 1.9 to 4.7 min (1,123 units) | 48 MiB |
| 4096 units at 2.0 (decided) | 2048 x 2048 | 5 of 20 | 2,139 | 3.9 to 9.8 min (2,357 units) | 192 MiB |
| 4096 units at 1.0 (not measured) | 4096 x 4096 | Not tested | Same area | Same distance | 767 MiB, above the game's 2048-tile limit |

The decided world is the fourth row. It is rejected for most seeds today because rivers are sized by the raster;
[10.1](#101-what-the-checks-found) has the cause and [4.1](#41-the-recipe-is-not-resolution-independent) the fix.
The 2048-unit world works today if you need one sooner.

In Elderglen today the endgame court is 48 units across, which is wider than the screen is deep, and 4,183 units
of road cover 6.4% of the land. The world is crowded because it is small, not because it has too much in it.

Two things must change with the world size:

- **Content budgets are counts, not densities.** `RegionCount` (at most 64), `SitesPerRegion` (at most 6), three
  landmarks and four to eight landings do not grow with area. Measured: 26 to 28 sites and 12 regions at every
  world size, which is one site per 5 screens at 1024 units and one per 82 at 4096. Express them per unit of area
  or per region size. **Decided** ([section 10](#10-decisions)): density varies by region and averages about one
  site per 10 screens, which at 4096 units is about 215 sites in about 100 regions.
- **The profile defaults do not match the game.**

| Setting | Generator default | Game value | Game source |
| --- | ---: | --- | --- |
| Player radius | 1.0 | 0.35 | `ProjectileRules.PlayerRadius` |
| Movement speed | 6 | 4 to 10 | `ActorRules.MinMoveSpeed`, `MaxMoveSpeed` |
| Camera footprint | none | 42 units deep, 74.7 wide at 16:9 | `GameplayViewRules`, `GameplayView` |
| Enemy acquire and fire range | none | 14 and 10 units | `SPAWN_DIRECTOR.md` |
| Enemy bullet radius and lifetime | none | 0.2 units, 4 s | `ProjectileRules` |

Keep these in one small scale file that both projects read, and have the generator derive road width, court
size, obstacle gaps and safe radii from it. The atlas exposes extent, player radius and arena radius, but not
movement speed or route width.

## 4. What limits how interesting the maps are

### 4.1 The recipe is not resolution-independent

**Measured.** Terrain only, default options, extent 1024, mean of seeds 1337, 42 and 8128.

| Metric | 512 (2.0 u) | 1024 (1.0 u) | 2048 (0.5 u) | 4096 (0.25 u) |
| --- | ---: | ---: | ---: | ---: |
| Land, % of map (control) | 41.1 | 40.0 | 40.0 | 39.8 |
| Coastal band (beach, rocky shore, salt marsh), % of land | 7.9 | 4.7 | 2.4 | 1.2 |
| Median depth of that band, world units | 4.0 | 2.0 | 1.0 | 0.5 |
| Rocky shore, % of land | 0.25 | 0.02 | 0.001 | 0 |
| Marsh, % of land | 0.08 | 0.34 | 0.73 | 0.87 |
| Forests, % of land | 8.0 | 8.0 | 9.1 | 13.0 |
| Badlands, % of land | 3.0 | 3.4 | 2.8 | 1.9 |
| River tiles, % of map | 0.91 | 1.87 | 1.88 | 2.00 |
| Lakes | 146 | 201 | 216 | 230 |
| Land steeper than the rocky-shore threshold (0.055), % | 0.26 | 0 | 0 | 0 |
| Land flatter than the salt-marsh threshold (0.02), % | 89.7 | 99.5 | 100 | 100 |
| Median slope per world unit (control) | 0.0048 | 0.0049 | 0.0049 | 0.0050 |

The terrain itself is stable: land share, mountain and snow shares and slope per world unit do not move. What
moves is everything that compares a per-tile quantity with a fixed number. At 2048, the resolution Elderglen
uses, the beach is one unit deep, narrower than the player is wide, and the rocky-shore rule can never fire.

Causes, all **Read**:

- [BiomeClassifier.cs](../src/ProceduralWorld.Core/World/BiomeClassifier.cs): `coastReach` is at most about 6.8
  **tiles**, and the slope thresholds 0.055, 0.02 and 0.025 are elevation change **per tile**.
- [WorldGenerator.cs](../src/ProceduralWorld.Core/World/WorldGenerator.cs), `BuildMoisture`: the inland drying
  (`carry -= 0.0009f`), the relaxation (`Lerp(carry, 0.55f, 0.006f)`), the ocean recharge and the coastal humidity
  falloff (`MathF.Exp(-shore[i] * 0.055f)`) are all per tile. The three-by-three smoothing passes are too.
- [HydrologyPlanner.cs](../src/ProceduralWorld.Core/World/Hydrology/HydrologyPlanner.cs): at 512 the channel
  radius is under one tile, so every river is exactly one tile wide. From 1024 up the width scales with
  resolution, and river area roughly doubles.

**The same confusion breaks larger worlds. Measured.** The hydrology code does scale its constants, by
`resolution = max(width, height) / 512`. That keeps physical sizes steady only while the extent stays at 1024.
Change the extent and those features follow the raster instead of world units. Continent, default profile, seeds
0 to 19, 2 units per tile in every row:

| World | Tiles | Median east-west river run | Accepted |
| --- | --- | --- | --- |
| 1024 units | 512 x 512 | 1 tile, 2 units | 20 of 20 |
| 2048 units | 1024 x 1024 | 4 tiles, 8 units | 20 of 20 |
| 4096 units | 2048 x 2048 | 8 tiles, 16 units | 5 of 20 |

A road may cross at most 16 world units of river, so at 4096 units most layouts fail, every one with "a regional
road would require an excessively long river crossing". Elderglen's rivers have the same 8-tile width, which is 4
units at its 0.5-unit tile.

Fix: use two scale factors instead of one, and name them.

- **Map-relative**, `max(width, height) / 512`, for anything that describes the shape of the land or the climate
  across it: slope thresholds, moisture drying and relaxation rates, coastal humidity, smoothing passes.
- **World units**, 2 divided by the tile size, for anything a player walks past: river and stream width, beach
  depth, bridge spans, road widths.

The two are equal at an extent of 1024, which is why the code never needed to tell them apart. In the classifier
and the moisture pass, multiply slope by the map-relative factor and convert the per-tile rates; measure beach
depth in world units. Then add two tests: biome shares at 512, 1024 and 2048 tiles agree within a tolerance at a
fixed extent, and river width in world units is the same at 1024, 2048 and 4096 units. This changes output, so it
needs a generator version bump.

**Decided** ([section 10](#10-decisions)): river width varies with river size and is set in world units. Streams
are 2 units, most rivers 4 to 8, and a few great rivers about 16, which roads cross upstream.

### 4.2 Biome variety is narrower than the catalogue

**Measured.** 40 seeds per shape at 512 x 512 with default options. Each cell shows how many of the 40 worlds have
the biome on at least 0.5% of their land, and the mean share.

| Biome | Island | Continent | Archipelago |
| --- | --- | --- | --- |
| Grassland | 40 (38.3%) | 40 (41.4%) | 40 (34.8%) |
| Desert | 0 (0.00%) | 0 (0.00%) | 0 (0.00%) |
| Glacier | 0 (0.00%) | 0 (0.00%) | 0 (0.00%) |
| Rainforest | 0 (0.17%) | 0 (0.08%) | 0 (0.09%) |
| Marsh | 4 (0.30%) | 0 (0.10%) | 0 (0.11%) |
| Rocky shore | 0 (0.15%) | 0 (0.24%) | 40 (5.55%) |
| Tundra | 6 (0.26%) | 37 (1.31%) | 7 (0.34%) |
| Boreal forest | 19 (0.55%) | 40 (2.43%) | 35 (1.60%) |
| Volcanic | 23 (1.33%) | 22 (1.03%) | 22 (1.02%) |
| Blightlands | 9 (0.25%) | 4 (0.21%) | 8 (0.19%) |

A typical world shows 12 to 14 of the 20 natural land biomes. Three never appear, and the two that define the
endgame are often close to absent.

Why desert and rainforest are missing, **Read**: the moisture formula has a floor near 0.20 on warm land
(`0.22 + carry * 0.46 + ...`, scaled by temperature), and desert needs moisture under about 0.19, so desert is
unreachable without a negative moisture bias. Rainforest needs warm land above 0.72 to 0.78, which the default
climate rarely produces.

Why Blightlands is missing, **Measured**: [BiomeClassifier.cs](../src/ProceduralWorld.Core/World/BiomeClassifier.cs)
places the Blightlands line at `1 - 0.16 * DifficultyStrength`, but `BuildDanger` multiplies danger by that same
strength, so danger can never exceed it. At the default of 0.85 the line (0.864) is above the highest possible
danger (0.85). The biome appears only where the dither noise pushes a tile over.

| Difficulty strength | Blightlands line | Highest land danger | Land at or above the line | Blightlands, % of land | Volcanic | Ash waste |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0.85 (default) | 0.864 | 0.849 | 0.000% | 0.24 | 1.54 | 2.91 |
| 0.95 | 0.848 | 0.947 | 4.2% | 2.28 | 3.38 | 4.56 |
| 1.00 | 0.840 | 0.997 | 6.1% | 3.47 | 4.50 | 5.49 |

Continent, 512 x 512, mean of seeds 0 to 19.

Fixes, cheapest first:

1. **Measure the danger-biome lines from the strength, not from 1.** Compare `danger / strength` with the lines,
   or scale the lines by the strength. This is a one-line change and gives the endgame biome real area at every
   strength. Better still, give these biomes area targets: the top 4% of land by danger is Blightlands, the next
   6% volcanic or ash.
2. **Calibrate climate by percentile**, the way `CalibrateSeaLevel` already calibrates elevation. Remap land
   temperature and moisture so each world spans the whole Whittaker diagram. Every biome then appears, in amounts
   set by the thresholds.
3. **Add biome provinces.** Give each region a climate offset so neighbours contrast, and allow enclaves: an
   oasis in desert, a glade in forest, hot springs in tundra.
4. **Add rare signature biomes** (salt flats, crystal fields, petrified forest, mushroom groves), each with its
   own obstacles and hazards. This needs the biome table to become data ([7.2](#72-content-as-data)).

### 4.3 Terrain never blocks movement

**Measured**: the shipped map has 0 impassable land tiles. Under generator rules the median playable tile is 11.3
units from the nearest blocker, and every such blocker is water or the map edge. Under game rules there are none
apart from the three landmark pads.

**Read**: [TraversalMap.cs](../src/ProceduralWorld.Core/World/Gameplay/TraversalMap.cs) blocks a tile only when its
biome is not passable, which means water other than streams, and glacier. Slope is computed, stored and never
consulted. Mountains and snow peaks are open ground.

Three changes, in order of value:

1. **One traversal table, shared by both projects.** **Decided** ([section 10](#10-decisions)): deep ocean, ocean,
   lake and river block; shallow water, reef and stream slow; glacier stays walkable and slow, as in the game
   today. That gives coasts, bridges and crossings the meaning the generator already builds for them. Three
   things follow. In the generator, shallow water, reef and glacier block today and must become walkable. In the
   game, water has to block walking without stopping bullets or being drawn as a wall, which the single
   `Obstacle` flag cannot express ([10.2](#102-work-each-decision-requires)). And the rule travels with each
   world's archive: Elderglen gets it first, in a repackaged archive with unchanged terrain, where it was
   measured to strand nothing ([10.1](#101-what-the-checks-found)).
2. **Cliffs and terraces.** In highland and badland biomes, quantize elevation into steps and mark the step edges
   as blocking where slope per world unit exceeds a threshold. Guarantee passes with the trial-and-rollback
   pattern the bridge planner already uses. This turns mountains into ridges, plateaus and valleys with
   chokepoints, which is the largest single gain for map structure.
3. **Obstacles**, covered in [section 5](#5-procedural-obstacle-placement).

### 4.4 Every world has the same layout

**Read.** `BuildDanger` is centre proximity raised to a power, plus noise and altitude. Every world is a safe
coast around a lethal centre, with three landmarks on one road and a ring road with spokes. A seed changes the
outline, not the structure. `DestinationScore` and `RoadNetworkPlanner.Polar` both assume a single centre.

Replace the centre with a small set of danger sources (points or polylines with falloff) chosen by a layout
archetype: radial as today, twin peaks, a spine range with passes, a caldera with an island endgame, an island
chain with one tier per island, or a frontier with a one-sided gradient. The road planner then connects landings
to the nearest source through junctions, as it does now for one.

### 4.5 Regions ignore the landscape

**Measured** on the shipped world: twelve regions with three of the four themes (Glass Barrens 5, Tidal Foundry 5,
Rootbound Archive 2, no Highland Remnant). Eleven of the twelve have a mean danger between 0.17 and 0.37.

**Read**: `RegionPlanner` picks farthest-point seeds and grows them by four-connected breadth-first search. Borders
ignore rivers, ridges, biomes and danger, and the theme is a majority vote among four hard-coded values.

Grow regions with a cost that makes rivers, cliffs and biome changes expensive, so borders follow them. Seed
regions per danger band so a region means a difficulty. Move themes to data and allow more than four. Give regions
names and modifiers. The decided density ([section 10](#10-decisions)) makes this more pressing: about 100
regions is above today's limit of 64, and with four themes each would repeat about 25 times.

### 4.6 Points of interest are paving

**Measured** on the shipped world: 26 sites drawn from 7 of the 12 recipes, 14 encounters with none above Severe,
three landmarks.

**Read**: [WorldSite.cs](../src/ProceduralWorld.Core/World/Gameplay/WorldSite.cs),
[SiteTemplate.cs](../src/ProceduralWorld.Core/World/Gameplay/SiteTemplate.cs) and
[LandmarkTemplate.cs](../src/ProceduralWorld.Core/World/Gameplay/LandmarkTemplate.cs) hard-code twelve recipes and
three landmark patterns as `switch` statements that paint floor tiles. Nothing has walls or cover. Encounter spawn
points are a fixed three-by-three lattice. The game uses none of it.

Make sites and landmarks tile templates stored as data, with obstacle cells, entrances and spawn sockets, rotated
and mirrored on placement. For a bullet hell the important kind is the arena: a court with an authored cover
pattern (ring of pillars, cross walls, offset blocks) that the encounter's bullet patterns are designed against.

### 4.7 Roads and rivers

**Read.** [RoutePlanner.cs](../src/ProceduralWorld.Core/World/Gameplay/RoutePlanner.cs) is eight-direction A* whose
cost is step length, danger and a river penalty. There is no slope or biome cost and no smoothing, so roads are
long straight runs at multiples of 45 degrees, and every road has the same width and surface. Rivers follow eight
flow directions, which the watershed document already notes.

Add slope and biome cost, smooth the result, and introduce a hierarchy: causeway, track, hidden path. Let streams
form fords so not every crossing is a stone bridge. Add waterfalls where a river crosses a cliff step. River width
is decided: it varies with river size, in world units ([4.1](#41-the-recipe-is-not-resolution-independent)).

### 4.8 No hazards

Every walkable tile differs only by speed. Lava that damages, ice that slides, mud that slows, tall grass that
hides and vents that erupt on a timer are standard top-down terrain and suit a bullet hell well. They need new
tile semantics in the game, so they belong after obstacles.

## 5. Procedural obstacle placement

### 5.1 What the game supports now

**Read**, game repo.

- A tile with `TileFlags.Obstacle` blocks movement (`TileCollision`), ends enemy bullets
  (`EnemyManager.IsFlightOver`), stops raycasts (`TileRaycast`) and is avoided by the spawn director. With
  `BlocksVision` it also blocks sight and fog reveal (`FieldOfView`). So a solid obstacle expressed as tile flags
  already works end to end in gameplay.
- There is one flag for movement and bullets together. An obstacle that blocks walking but not bullets cannot be
  expressed yet.
- The client draws any obstacle or vision-blocking tile as a raised wall block, and chooses a prop for it from
  neighbouring biomes. Non-blocking dressing is placed client-side by a coordinate hash (`TileChunk.GroundProps`).
- The only authored obstacles are the three landmark pads. Each is a three-by-three or five-by-three block of
  `Wall` tiles whose centre tile's biome selects the artwork. That overwrites the ground biome and does not scale
  past a handful of kinds.

### 5.2 Model

Four concepts, all data.

**Archetype**: one kind of object. Stable string id, footprint in world units, collision class, height class for
client fading, tags, variant count, rotation rule.

**Collision class**:

| Class | Blocks walking | Blocks bullets | Blocks sight | Examples | Game support today |
| --- | --- | --- | --- | --- | --- |
| Solid | Yes | Yes | Yes | Trunks, boulders, pillars, walls | Yes, as `Obstacle` and `BlocksVision` |
| Low | Yes | No | No | Stumps, logs, fences, pits, rubble | No. Needs a bullet-blocking bit separate from `Obstacle`; deep water needs the same thing |
| Concealment | No | No | Yes | Tall grass, canopy, mist | No. A vision-only tile is drawn as a wall |
| Hazard | No | No | No | Lava, thorns, ice | No. Needs a tile effect |
| Cosmetic | No | No | No | Flowers, pebbles | Yes, client-side, never in the archive |

**Scatter rule**: where archetypes go. Biomes, optional region theme and danger range, weighted archetype list,
minimum spacing in world units, a patch noise that makes groves and clearings, limits on slope, moisture and
distance to water or roads.

**Structure**: a small tile template of obstacle and open cells (broken wall, stone circle, pillar ring, fallen
log cluster), placed as one compound object.

An example of both files. Names and fields are proposals.

```yaml
# obstacles/oak.yaml - the file name is the archetype id and is never renamed
footprint: { shape: circle, radius: 0.6 }   # world units, rasterized to the tile grid
collision: solid
height: tall                                # client fade and occlusion only
tags: [vegetation, tree]
variants: 4
rotation: free
```

```yaml
# scatter/temperate-forest.yaml
biomes: [TemperateForest, BorealForest]
layers:
  - archetypes: { oak: 3, birch: 2, mossy-boulder: 1 }   # weights
    spacing: 4.5                                # minimum centre distance, world units
    patch: { wavelength: 40, coverage: 0.58 }   # groves and clearings
    slope: { max: 0.012 }                       # per world unit
  - structure: fallen-log-cluster
    per10000SquareUnits: 0.4
```

### 5.3 Placement

Run as a pass after roads, sites and encounters are planned and before the final traversal, regions and
validation.

1. **Keep-out field.** Mark every reserved tile (roads, courts, landings, crossings, entrances, sites, no-spawn
   areas) and compute its distance field. Obstacles stay a margin beyond it.
2. **Candidates from hashes.** For each rule, lay a grid of cells one spacing wide in world coordinates. Each cell
   yields at most one candidate whose position, size, variant and acceptance come from a hash of the world seed,
   the rule and the cell. There is no shared random stream and no dependence on the raster.
3. **Density from noise in world units.** A candidate survives if the patch noise at its position passes the
   rule's coverage threshold and the local biome, slope and moisture match.
4. **The gap rule.** Accept a candidate only if every blocker of any kind, including water, the map edge and
   other obstacles, is at least a gap `G` from its footprint.
5. **Commit largest first**: structures, then large solids, then small ones.
6. **Validate** as a separate step that knows nothing about how placement was done: every previously playable
   tile that still fits an actor is still reachable, every road step keeps its clearance, every spawn point is
   free.

The gap rule is what makes this safe. If `G` is at least twice the radius of the largest actor that must pass,
plus two tiles for rasterization, the ring of width `G` around each obstacle is free, so an actor can always walk
around it and no path that existed before can be cut. Connectivity holds by construction. Scatter never needs a
global flood fill; only structures that form walls on purpose need a local check, and the bridge planner already
has that pattern.

Other constraints worth encoding as rules, because they are what make cover fair in a bullet hell:

- No obstacle touches another only at a corner. The game treats a diagonal pinch as closed for walking and for
  sight, so it reads as a gap that is not one.
- No sight-blocking obstacle within a set distance of a landing or a court entrance.
- A cap on obstacle coverage per danger tier, so starter areas stay open.
- Arena cover comes from authored templates, not scatter.

### 5.4 Prototype result

**Measured.** I ran the algorithm above on the shipped Elderglen map using only data already in the archive:
eight illustrative rules, a 3-unit gap, a 2-unit margin beyond reserved footprints. This is a feasibility check,
not tuned content.

| Result | Value |
| --- | --- |
| Candidates in matching biome patches | 4,088 |
| Placed | 1,910, about 15 per screen |
| Rejected: too close to water or the edge / a reserved footprint / another obstacle | 576 / 351 / 1,251 |
| Obstacle tiles | 22,086, which is 1.41% of playable tiles |
| Obstacle tiles on roads, courts, landings, sites or no-spawn areas | 0 |
| Playable tiles cut off from the entry, actor radius 1.0 and 0.35 | 0 and 0 |
| Road centreline tiles below route clearance (7,282 checked) | 0 |
| Encounter spawn points obstructed (54 checked) | 0 |
| Distance to nearest blocker, median and 90th percentile, before | 11.3 and 27.3 units |
| The same, after | 4.3 and 12.3 units |
| Time at 2048 x 2048, one thread: distance fields, placement, validation | 119 ms, 16 ms, 163 ms |
| Sparse records | 1,910 x 8 bytes, 15 KiB before compression |

Positions, sizes and acceptance in the prototype are order-independent. The neighbour check runs in row order,
which is deterministic for a baked archive. If obstacles are ever generated per chunk at runtime, resolve
conflicts by hashed priority within a fixed halo instead.

### 5.5 A starting catalogue

| Biomes | Solid | Low | Concealment or hazard | Structures |
| --- | --- | --- | --- | --- |
| Grassland, savanna, shrubland | Lone trees, boulder groups, termite mounds | Fallen logs, hedges | Tall grass | Stone circle, shepherd wall |
| Temperate, boreal and rain forest | Trunks in groves with clearings, mossy boulders, giant roots | Stumps, logs | Canopy, thicket | Hollow tree, overgrown ruin |
| Beach, rocky shore, salt marsh | Sea stacks, rock shelves, mangrove roots | Driftwood, tide pools | Reed beds | Shipwreck ribs |
| Marsh, stream, shallow water | Deadwood, standing stones | Stepping boulders | Reeds; sinkholes | Rotted jetty |
| Desert, badlands | Hoodoos, spires, mesas | Bone piles, dry-wash walls | Cactus; dune crests that slow | Buried colonnade |
| Tundra, alpine meadow, rocky mountain | Scree boulders, standing stones, dead pines | Cairns | Snow drifts that slow | Avalanche field |
| Snow peak, glacier | Ice shards, seracs | Crevasses | Whiteout patches | Frozen camp |
| Ash waste, volcanic, blightlands | Basalt columns, obsidian, charred trunks, blight growths | Fissures | Lava vents, miasma | Collapsed bastion |
| Roads, courts, inlays | Broken pillars, wall fragments, statues, milestones | Rubble, braziers | None | Gatehouse ruin, arena cover rings |

The client already has art for mossy boulders, driftwood rocks, a monolith, an archway and a milestone, which is
enough for a first pass on forest, shore and road.

### 5.6 Output and hand-off to the game

**Decided** ([section 10](#10-decisions)): blocking obstacles are baked into the archive by the generator, and the
catalogue lives in this repository with a snapshot inside each archive.

Three additions to the archive, all optional entries, so an existing reader ignores them:

- **Collision plane**, one byte per tile: walking, bullets, sight, plus spare bits.
- **Object records**, sparse and indexed by chunk: stable id, archetype index, position, rotation, variant.
- **Catalogue snapshot** in the archive: archetype ids, footprints, classes and tags, so the game never depends on
  generator code or enum order.

Stages on the game side:

1. **Solid obstacles, no new gameplay code.** `PworldArchiveReader` reads the collision plane and adds `Obstacle`
   and `BlocksVision` to the tile flags, keeping the ground biome so blending still works. Movement, bullets,
   sight and spawning then work as they do for walls. Obstacles appear as raised blocks. A changed archive is a
   new pinned file: a new hash in a fixed outworld's manifest, or a new epoch for a world in the game's world
   registry.
2. **Walk-only blocking.** Add a bullet-blocking bit separate from `Obstacle`, so a tile can stop walking without
   stopping bullets or sight and without being drawn as a wall. The water decision needs this as soon as it is
   applied, which is why it comes before art. It also enables low obstacles. Tile flags have four free bits and
   wire enums are append-only, so this is additive.
3. **Art per archetype.** Send object records for discovered chunks and map archetype id to a prop on the client,
   with a generic boulder for unknown ids. An unknown id must still block.
4. **Concealment.** Stop drawing vision-only tiles as walls.
5. **Hazards**, with whatever tile-effect model the game adopts.

The landmark pads become ordinary authored placements in the generator's override layer
([8](#8-world-management-features)) rather than a hand-edited zip entry.

## 6. Archive and integration contract

### 6.1 Determinism

**Measured.** The shipped archive came from the browser build: its metadata has bare line feeds where a native
Windows export has carriage return and line feed, and it uses a difficulty curve and warp that the command-line
exporter cannot set. I regenerated its recipe natively and compared.

| Check | Result |
| --- | --- |
| Terrain fingerprint, native against the shipped archive | Identical |
| Tiles that differ | 0 of 4,194,304 |
| Binary chunk entries, terrain and gameplay layers | 512 of 512 identical |
| `gameplay.json` and `hydrology.json` | Identical once line endings are normalized |
| `contentHash` | Different |
| The same in-memory world exported twice four seconds apart: file SHA-256 | Different |
| The same: `contentHash` | Identical |

So the generator is deterministic across the two runtimes for this world, including gameplay construction, and
the documentation can say so with evidence. The archive bytes are not: the content hash depends on the platform's
line ending, and the zip records the export time.

That matters because the game pins archives by file hash. Today the pinned file cannot be reproduced from its
recipe, even on the same machine.

Fixes: write JSON with a fixed line feed, write zip entries in a fixed order with a fixed timestamp, and add a
test that exports twice and compares bytes. Then a build can prove that an archive is exactly its recipe plus a
generator version.

One world on two runtimes is not a guarantee. Nine lines call `MathF.Pow`, `MathF.Exp`, `Math.Atan2`, `Math.Sin`
or `Math.Cos`, whose last bit can differ between C libraries. Add golden fingerprints checked on Windows, Linux
and the browser build; replace those calls only if a platform disagrees.

### 6.2 The reference reader accepts damaged archives

**Measured**, by editing a valid 512 x 320 archive in memory and calling `WorldArchiveReader.Read`.

| Change to the archive | `Read` | `VerifyIntegrity` |
| --- | --- | --- |
| None | Succeeds | Passes |
| Manifest lists one chunk fewer | Succeeds, with a hole of default tiles | Fails on fingerprint |
| A chunk moved so it crosses the right edge | Succeeds; tiles wrap into the next rows | Fails on fingerprint |
| A chunk moved far outside the map | Throws `IndexOutOfRangeException` | Not reached |
| Two chunks claim the same tiles | Succeeds | Fails on fingerprint |
| Gameplay metadata edited: landmark renamed and moved, entry moved | Succeeds | **Passes** |

`VerifyIntegrity` is optional and callers must remember it. It checks the terrain fingerprint and nothing else,
so gameplay and hydrology metadata are not covered. The writer computes `contentHash` and no code compares it.
`WorldArchiveReadOptions.LoadAllChunks` is set by callers and never read.

The game's own preflight (`WorldMapValidation.ReadBounded`) is stricter: it checks bounds, exact coverage, overlap
and sizes before allocating. Move those checks into the reference reader, verify the content hash on read, and
throw `InvalidDataException` for every malformed input. Also record which fingerprint format an archive uses and
verify with that format; at present, adding any generation option changes the fingerprint layout and every older
archive would fail verification.

### 6.3 Size

**Measured** on the shipped archive: 20,047,424 bytes, of which terrain is 19,405,441.

| Terrain encoding, deflated per chunk | Bytes | Share of today |
| --- | ---: | ---: |
| As shipped: 11 interleaved bytes per tile | 19,405,441 | 100% |
| One plane per field | 9,223,588 | 47.5% |
| One plane per field, each value stored as the difference from its left neighbour | 7,120,020 | 36.7% |
| Only the fields the game reads (biome, danger, 16-bit elevation), planes with differences | 4,477,282 | 23.1% |
| The same with elevation as the 8 bits the game keeps | 1,014,196 | 5.2% |

A lossless planar layout takes the whole archive from 20.0 MB to about 7.7 MB. Elevation is over half of what
remains (3.8 MB) and slope another 1.2 MB; slope and shore distance can be recomputed from elevation and need not
be stored. A runtime profile containing only what the server reads would be about 1.1 MB.

The game repository also stores the world twice, 20 MB each, because the second copy adds a 166-byte landmark
entry. An override file beside one base archive removes the duplicate.

### 6.4 Where the contract is fragile

All **Read**.

- **Biome ids are enum ordinals.** The archive stores the C# ordinal and the game adds one. Inserting a biome in
  either enum silently renames tiles. Appending one to the generator's enum does not work either: its ordinal
  lands on the game's `Wall` entry, the reader maps it to `Unknown`, and the validator rejects the map. The
  manifest has no biome table, although the export plan called for one.
- **The 11-byte record is hard-coded in the game's reader and validator.** A new layout must be a new schema
  version, and version 1 must stay readable for as long as Elderglen is pinned.
- **Options are stored as a serialized C# record.** A property missing from an old manifest takes the current
  default on read, which is the behaviour the export plan warned against.
- **A terrain-only export borrows an extent of 1024**, which the plan also says not to do.
- **The game finds the generator by absolute path.** `WorldLoader` searches
  `C:\Users\spagu\dev\DevRPG\procedural-game-world\artifacts` and shells out to `dotnet run` on the benchmark
  project to export a seed.
- **The same types exist twice.** The game has its own manifest and gameplay DTOs, biome table and danger bands.
- **The documentation has drifted.** The export plan describes `WorldArchiveLoader`, `ImportedWorld`,
  `WorldPalette`, `WorldMapVisualizer` and `WorldImportEditor`, none of which exist in the game now, and a 512 x 320
  reference world where the game ships 2048 x 2048. The README still lists engine-ready archives as future work.

### 6.5 Proposed schema version 2

- Catalogues in the manifest: biomes, obstacle archetypes, region themes, each as stable string id plus numeric
  index for that archive. Readers map by id.
- Layers as named planes with declared type, resolution and encoding, so layers can have different resolutions
  and optional ones can be skipped.
- Generation options written field by field, with every field required.
- A content hash over canonical bytes, verified on read, and the fingerprint format recorded and honoured.
- Deterministic bytes.
- A small shared library targeting `netstandard2.1` that holds the reader, the data model and the enums, used by
  the generator, the game server and Unity. The game server targets `net10.0` and can reference the generator
  directly for anything it needs to build at run time.

Rule to keep: an archive is the source of truth. The game never regenerates a pinned world from a seed, and a
version 1 reader is kept for as long as a version 1 archive is pinned.

**Decided** ([section 10](#10-decisions)): the catalogue lives in this repository and each archive carries a
snapshot. The traversal table is part of that snapshot, so each world carries its own movement rules instead of
the game holding one default for every map. Elderglen gets the table too, in a repackaged archive with unchanged
terrain. The archive pinned today has none and keeps today's rules, so fixtures and captures made against it
stay valid.

## 7. Engineering: modernizing and future-proofing

### 7.1 A pass pipeline

**Read.** `GameplayPlanner.Build` is one method of about 360 lines with nested local functions, and terrain passes
are a fixed list in `GenerateDetailed`. Obstacles, cliffs and hazards each need to slot in at a specific point and
bump a version.

Make a pass a first-class thing with a name, a version, declared inputs and outputs, and its own seed stream.
Record the list of pass versions in the manifest. One generator version number then stops having to describe
everything.

**Decided** ([section 10](#10-decisions)): Elderglen's continent stays a candidate for the next outworld. So the
passes that shape the land (land mask, elevation and sea level) must stay selectable at today's versions after
they change, which is what recorded pass versions are for. Without that, the first change to any of them makes
that continent unrepeatable.

### 7.2 Content as data

Biomes, region themes, site recipes, landmark patterns, encounter families and obstacle archetypes are all
`switch` statements or static arrays. Move them to files with stable string ids, the way the game's `GameData`
works, and snapshot what was used into each archive. The game's rule that ids are never renamed then applies to
world content too. It is decided that these files live in this repository ([section 10](#10-decisions)).

### 7.3 Smaller items

- **Reservation flags are full.** `GameplayReservation` is a byte and uses all eight bits. Widen it before adding
  obstacle keep-outs.
- **Seed streams are offsets.** Fields use `Seed + 11`, `Seed + 12`, and so on, so world 1338's first warp field
  is world 1337's second. The quality corpus uses consecutive seeds, so its worlds are not independent. Derive
  each stream by hashing the seed with the stream's name. This changes output, so it has to arrive as a new
  stream version with the offset scheme still selectable, or Elderglen's continent is lost
  ([7.1](#71-a-pass-pipeline)).
- **Noise is sampled in normalized map coordinates**, so a feature's size is a fraction of the map. For anything
  gameplay-sized, sample in world units, as the obstacle prototype does.
- **Wind is fixed west to east**, scanned row by row. Make the direction an option.
- **Site and landmark ids** are positional (`(region - 1) * 6 + slot + 1`). They need to be stable ids before the
  game stores anything against them.

### 7.4 Performance

**Measured**, native, 2048 x 2048 with gameplay: 8.9 s in total, of which gameplay construction is 4.5 s and
hydrology 2.4 s. Terrain only: 0.37, 0.55, 2.9 and 14.9 s at 512, 1024, 2048 and 4096.

| Building block at 2048 x 2048 | Time |
| --- | ---: |
| Clearance field | 25 ms |
| Connectivity labelling | 81 ms |
| Region planning | 180 ms |
| One route search, landing to endgame (480 tiles long) | 194 ms |

The clearance field is cheap, so rebuilding it several times is not the problem. A single route search costs as
much as region planning, and the road planner issues dozens of them: up to 24 coastal candidates per landing, and
loop arcs that run through a per-step predicate calling `Math.Atan2`. That is the likely bulk of the 4.5 s; I did
not instrument it.

- Compute one cost field outward from the core and one from each junction, and read every approach off those
  fields, instead of one search per candidate.
- Plan roads on a coarser navigation grid and refine the chosen corridor.
- Replace the general priority queue in the watershed pass with a bucket queue over quantized elevation.
- Longer term, run climate, hydrology and layout on a fixed physical grid of 4 to 8 units per cell, and derive
  gameplay tiles from it. A 4096-unit world is then 512 to 1024 cells a side for the expensive passes, whatever
  the tile size.

### 7.5 Tests and CI

- CI runs on Windows only. Add Linux and a browser-build fingerprint check against golden values.
- `VerifyIntegritySucceedsOnExistingStagedWorldArchive` returns early when its file is missing, and the file is
  under an ignored folder, so in CI it always passes without testing anything. Generate the fixture in the test
  or mark it skipped.
- `ExportDeterminismSameWorldProducesSameContentHash` exports twice in one process, which cannot see the
  platform difference found in [6.1](#61-determinism).
- The quality sweep reports and always exits successfully. Give it thresholds and make it a gate.
- Add the resolution test from [4.1](#41-the-recipe-is-not-resolution-independent) and a biome-coverage test from
  [4.2](#42-biome-variety-is-narrower-than-the-catalogue).

### 7.6 Housekeeping

- The atlas export and import work (ten files, about 435 added lines) has been uncommitted since September.
- `publish-webc/` is 94 MB, untracked and not ignored; `.gitignore` covers only `publish-web/`.
- `docs/meal-plan.md` and `docs/meal-preferences.yaml` are tracked and unrelated to the project.
- `docs/bullet-hell-mmo-world-streaming-implementation-plan.md` is untracked.
- The benchmark project is also the export tool. Split out a small command-line tool
  ([8](#8-world-management-features)).

## 8. World management features

- **Recipe files.** One file holds everything that defines a world: options, profile, layout archetype, catalogue
  versions, override layer. It is the unit you review, version and regenerate from.
- **A command-line tool**: `generate`, `export`, `validate`, `inspect`, `diff`, `render`, `sweep`, `repack`. It
  replaces the export path inside the benchmark and the game's shell-out to it. `repack` adds or replaces one
  entry in an existing archive and copies the rest byte for byte. Decision 9 needs it first: Elderglen with the
  traversal table, starting from the landmark-pads archive the game pins today ([section 10](#10-decisions)).
- **A curator.** Generate many seeds for a recipe, score each on measurable properties (biome coverage, route
  length, chokepoint count, cover density by tier, landing balance, crossing spacing), and write a contact sheet
  of thumbnails with scores. Choosing a world becomes picking from the best twenty. For the next outworld,
  Elderglen's recipe is one of the candidates ([section 10](#10-decisions)).
- **World diff.** Compare two archives tile by tile and record by record, and render a heat map. The game pins
  every world by hash, so any change means pinning a new archive; this shows what the new one changes.
- **An override layer.** A small authored file applied by a dedicated pass: place or remove an obstacle, pin a
  site, paint a biome patch, mark a no-build zone. It is validated like generated content and replaces
  hand-editing the zip.
- **Deterministic packaging and a world index.** An index of built worlds with recipe, fingerprint, content
  hash, quality report and thumbnail.
- **Atlas tools.** The camera and player overlay from [3.6](#36-recommendation), an obstacle view, recipe import
  and export, a shareable link that encodes the options, and two worlds side by side.
- **World phases.** One recipe plus a phase number gives variants of the same world: seasons, or the blight
  spreading outward one phase at a time. Each phase is its own pinned archive, which matches how the game's
  world registry schedules one frozen map per epoch.
- **Parcels from the generator.** Export land parcels that follow roads, rivers and region borders, for the
  game's land system, in place of a grid Voronoi diagram. The decision to release the next outworld through the
  registry raises its value: the registry's own parcel rule rejected all ten generated continents tried, because
  rivers and inlets split its cells ([10.1](#101-what-the-checks-found)). Parcels drawn along those features
  are connected by construction.
- **Dungeon and cave mode.** The same traversal, obstacle, encounter and archive code can build interiors: rooms
  and corridors, or cellular caves. The game server can call it in-process for fresh instances.

## 9. Feature backlog and roadmap

### 9.1 Generation features, by value for the game

| Feature | Value | Effort | Needs |
| --- | --- | --- | --- |
| Obstacle scatter and structures, baked into the archive (decided) | High | Medium | Collision plane in the archive |
| Traversal table: deep water blocks, shallows and glacier slow (decided) | High | Low here, medium in the game | Walk-only blocking in the game |
| Elderglen repackaged with the traversal table, terrain unchanged (decided) | High: it rehearses the contract on a map that exists | Low | Traversal table, walk-only blocking in the game |
| River width by river size and bridge limits in world units (decided) | High: the decided world cannot be built without it | Low to medium | Generator version bump |
| Content budgets as densities, varied by region (decided) | High at 4096 units | Low to medium | Generator version bump, region limit above 64 |
| Danger-biome thresholds measured from the strength | High | Very low | Generator version bump |
| Climate calibration by percentile | High | Low | Generator version bump |
| Resolution-independent classifier and moisture | High | Low | Generator version bump |
| Arena cover templates for encounters | High | Medium | Obstacles, templates as data |
| Cliffs and terraces with passes | High | Medium to high | Traversal table |
| Layout archetypes with several danger sources | High | Medium | Road planner generalization |
| Dungeon and cave interiors | High | High | Pass pipeline |
| Natural-boundary regions, more themes | Medium | Medium | Themes as data |
| Site and landmark templates with walls | Medium | Medium | Templates as data |
| Hazard tiles | Medium to high | Medium | Tile effects in the game |
| Road hierarchy, smoothing, fords | Medium | Low to medium | None |
| Parcels and epoch drafts exported with each world | Medium to high, now that the next outworld's land is to be owned (decided) | Medium | A registry that accepts supplied parcels |
| Biome provinces, enclaves, signature biomes | Medium | Medium | Biomes as data |
| World phases | Medium | Medium | Pass pipeline |
| Names for regions, rivers and peaks | Low to medium | Low | None |

### 9.2 Suggested order

Every step that changes output bumps the generator or layout version. Elderglen is pinned by hash, so none of
it reaches Elderglen except the repackaged archive in step 3. The order reflects the decisions in
[section 10](#10-decisions). The registry work those decisions add is in the game repository
([10.2](#102-work-each-decision-requires)). It can run alongside steps 1 to 3, and step 4 cannot finish
without it.

1. **Foundations.** World size and tile size as explicit inputs, with a shared scale file. The two scale factors,
   rivers sized in world units, and the relaxed cell rule. Danger-biome thresholds and climate calibration.
   Deterministic archive bytes, verified hash, strict reader. Commit the pending work and refresh the documents.
   Record pass versions before changing any pass that shapes the land, so Elderglen's continent stays
   repeatable.
2. **Obstacles, first version.** The catalogue in this repository. Archetypes and scatter rules as data, the
   placement pass, the gap rule and validation, the collision plane baked into the archive, an atlas view. Game
   reader support for solid obstacles.
3. **Contract.** The traversal table with deep water blocking, and walk-only blocking in the game. Rehearse it
   on Elderglen with a repackaged archive, and judge the crossings in play. Sight limits in world units with the
   20-tile cap. Schema version 2 with catalogues and planar layers. Shared library. Object records and per
   archetype art in the client.
4. **The 4096-unit outworld.** Content budgets as densities that vary by region, and a region limit above 64.
   Compare candidate worlds, Elderglen's continent among them, and export the chosen ones at 2 units per tile
   with an epoch draft. Run them first as fixed outworlds, with their own parcel size and outworld detection,
   then release them through the world registry.
5. **Structure.** Cliffs. Layout archetypes. Natural regions. Templates for sites, landmarks and arenas.
6. **Scale and semantics.** Coarse simulation grid with derived gameplay tiles. Low obstacles, concealment and
   hazards.
7. **Tooling.** Command-line tool, curator, diff, override layer, world phases.

## 10. Decisions

Recorded 2026-12-01, in two rounds. In the first you answered the six questions this review ended with, then two
follow-ups that came out of checking those answers against the generator and the game's code. In the second you
answered the four questions the first round left open, then one more that came out of checking those. The table
gives each answer and what it commits the work to. [10.1](#101-what-the-checks-found) has the checks,
[10.2](#102-work-each-decision-requires) the work each decision requires, and [10.3](#103-still-open) what is
left open.

| # | Question | Your answer | Intent |
| --- | --- | --- | --- |
| 1 | Gameplay tile size for the next outworld | 2 world units | Outworlds use the same tile as dungeons, hubs and arenas, so one set of tile-counted rules fits every map. Elderglen stays pinned at 0.5. |
| 2 | World size | 4096 units on the long edge, which is 2048 x 2048 tiles | A realm-sized world, about 2,100 screens of playable land against Elderglen's 125, inside the tile limit of the game's fixed-outworld path and at Elderglen's memory cost. |
| 3 | River width in that world (follow-up to 2) | Varies with river size: streams 2 units, most rivers 4 to 8, a few great rivers about 16 that roads cross upstream | Rivers are sized in world units instead of by the raster. Most can be fought across; great rivers are landmarks and real barriers. |
| 4 | Is Elderglen's 10-unit reveal and enemy radius intended? | No. Express these limits in world units in the game | Reveal and enemy disclosure mean the same distance on every map, whatever its tile size. |
| 5 | How those limits apply on Elderglen (follow-up to 4) | Add a per-map cap of 20 tiles | The next outworld gets the full 40 units. Elderglen keeps its 10-unit bubble at no added cost, because the full radius there proved too expensive. |
| 6 | Should water block movement? | Deep water blocks: ocean, lake and river block; shallows, reef and streams slow | Coasts, rivers, bridges and crossings shape movement, the same way in the generator and in the game. |
| 7 | Where do blocking obstacles come from? | Baked into the archive by the generator | Obstacles are part of the pinned, reviewable world. The server runs no placement code, and changing obstacles means pinning a new archive. |
| 8 | Where does the content catalogue live? | In this repository, with a snapshot inside each archive | The generator owns archetypes, scatter rules and the biome and region tables. The game maps ids to art and does not depend on generator code or enum order. |
| 9 | Should the water rule also apply to Elderglen? (second round) | Yes, as a new Elderglen epoch that carries the rule, with the terrain unchanged. See the note on "epoch" below the table | Elderglen is where blocking water gets playtested, before the new outworld exists. Its bridges and crossings start to matter. The rule travels with each world's archive instead of being a game-wide default. |
| 10 | How dense should sites and regions be in the 4096-unit world? (second round) | It varies by region: about one site per 10 screens on average, which is about 215 sites and 100 regions, with busy regions as dense as Elderglen and quiet wilderness between | The larger world has contrast: places worth travelling to and open ground between them, instead of Elderglen's density repeated everywhere. |
| 11 | Should glacier block movement? (second round) | No. It is walkable and slow, as the game treats it today | Frozen rivers are natural crossings and sea ice extends cold coasts. The game does not change; the generator's rule does. |
| 12 | Should the next outworld reuse Elderglen's continent? (second round) | Keep it as one candidate | The choice is made when the next world is picked, by comparing Elderglen's recipe with new seeds. Today's landmass passes stay selectable so the recipe stays reproducible. |
| 13 | How is the next outworld hosted? (follow-up to 2, second round) | Raise the world registry's limits to 2048 x 2048 tiles as part of this work | The next outworld is to be released and its land owned, not only run in local Development as Elderglen is. Decision 2 stands, and the registry work joins the plan. |

You left the free-text notes field empty both times one was offered.

Options you did not take:

- Tile size: 1 unit, or 0.5 units as on Elderglen.
- World size: 2048 units, or 1024 units as on Elderglen.
- River width: uniform at about 4 units as on Elderglen, uniform at about 8, or scaled with the world to about 16
  with a higher bridge limit.
- Elderglen's radius: fix only the next outworld, keep it as intended, or check in play first.
- Limits on Elderglen: a cap of 40 tiles, a coarse visibility grid followed by the full radius, or the full
  radius with today's code.
- Water: only ocean blocks, or all water stays walkable as today.
- Obstacles: placed by the server at load from pinned rules, or re-placed each realm cycle.
- Catalogue: in the game's `GameData`, or in a shared package.
- Water on Elderglen: new worlds only, or a changed game default for every map without its own rule.
- Density: Elderglen's density everywhere, one site per 20 screens everywhere, or today's counts.
- Glacier: split by kind with sea ice blocking, block all of it, or decide later.
- Elderglen's continent: commit to reusing it, or a new continent with the landmass code free to change.
- Hosting: a fixed outworld like Elderglen with the registry left for later (my recommendation), a world sized
  to fit the registry at 512 x 512 tiles, or decide later.

Decisions 4 and 5 together change nothing on any map that exists today: a dungeon already gets 40 units from its
20 tiles, and Elderglen stays capped at 20 tiles. What changes is the rule, which becomes "40 world units, at
most 20 tiles", so a future map behaves correctly whatever its tile size. Elderglen's small bubble remains until
the next outworld replaces it.

Decision 9 needs a correction to my wording, not to your answer. I offered it as "a new Elderglen epoch". In the
game an epoch belongs to a world published through the backend's world registry, and Elderglen is not one of
those: it runs as a fixed outworld, pinned by the archive hash in its manifest. In practice the decision means a
new pinned archive for Elderglen with the same terrain, which is how the landmark pads were added. A fixed
outworld has no land ownership, so nothing owned is reset. The same loose use of "epoch" was in the first-round
record and is corrected throughout. [10.1](#101-what-the-checks-found) has what I read in the game.

Decision 13 is larger than the question made it sound. I asked about a tile limit. The check that followed
found that the registry's parcel rule rejected all ten generated worlds tried, at the size the registry accepts
today. So "raising the limits" also means giving the registry parcel preparation that accepts natural terrain.
The game already has that code on its fixed-outworld path. [10.1](#101-what-the-checks-found) has the
measurements and [10.2](#102-work-each-decision-requires) the work.

### 10.1 What the checks found

All **Measured** on 2026-12-01, except where an item is marked **Read**. The first four items were checked
after the first six answers. For the second round, reachability under the water rule and the glacier figures
were measured before the questions, so they were asked with those results in hand. The crossings, the landings,
the density table and the hosting note came after the four answers, and the registry check after the fifth.

**The decided scale against today's generator.** Continent, default profile, seeds 0 to 19, 2 units per tile.
Values other than acceptance are medians over the accepted worlds; landing time is at the profile's speed of 6.

| World | Tiles | Accepted | Playable screens | Main route | Slowest landing to core | Sites | Screens per site | Median east-west river run |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| 1024 units | 512 x 512 | 20 of 20 | 137 | 486 units | 74 s | 27 | 5 | 2 units |
| 2048 units | 1024 x 1024 | 20 of 20 | 535 | 1,123 units | 160 s | 28 | 19 | 8 units |
| 4096 units | 2048 x 2048 | 5 of 20 | 2,139 | 2,357 units | 320 s | 26 | 82 | 16 units |

- Every rejection at 4096 units was "a regional road would require an excessively long river crossing". In a
  second, mixed sample of ten worlds (five continents, two islands, two archipelagos and the Elderglen recipe)
  two were accepted.
- The cause is in [4.1](#41-the-recipe-is-not-resolution-independent): `HydrologyPlanner` sizes channels from the
  raster, while `RoadNetworkConstruction` and `CrossingPlanner` limit a river run and a bridge span to 16 world
  units. At 2 units per tile that is 5.7 river tiles along a road against a typical 8.
- That limit is checked after the roads are planned. A road that crosses too much river fails the whole world
  instead of being routed elsewhere.
- Content does not grow with the world: the median is 26 to 28 sites, and 12 regions, at every size.
- `GameplayProfile.GetScale` accepts the default player radius of 1 at 2 units per tile and rejects 0.5 and 0.35.
- The Elderglen recipe is one of the accepted worlds, and its terrain is the same raster: 99.7% of tiles have the
  shipped map's elevation and 96.1% its biome. The differences are the constructed roads and courts.

**World-unit sight limits on Elderglen.** The game's own `FieldOfView.ComputeVisibleTiles` on the shipped map,
from 13 eye positions:

| Radius | On Elderglen | Sight pass, median | Sight pass, worst | Tiles revealed | As tile messages |
| --- | --- | ---: | ---: | ---: | ---: |
| 20 tiles (today, and the decided cap) | 10 units | 0.58 ms | 0.86 ms | 1,257 | 28 kB |
| 40 tiles | 20 units | 4.5 ms | 7.9 ms | 5,025 | 111 kB |
| 80 tiles | 40 units | 32.8 ms | 238.6 ms | 20,081 | 442 kB |

Walking at 10 units per second reveals about 800 new tiles per second (18 kB/s) at 20 tiles and about 3,200
(70 kB/s) at 80. A 33 ms sight pass per moving player is as long as one bullet step, which is why you chose the
cap. On a map with 2-unit tiles, 40 units is 20 tiles and costs what the first row shows.

**River width on Elderglen.** The median channel is 8 tiles wide: 4 units at Elderglen's tile, and 16 units if
the same raster is read at 2 units per tile.

**What an obstacle tile does in the game** (**Read**). Enemy and player shots both stop at an `Obstacle` tile
(`EnemyManager.IsFlightOver`, `ProjectileSystem`, `TileRaycast`), and the client draws it as a raised wall. The
archive reader never marks water as blocking, and `Tile.IsObstacle` excludes water biomes. So deep water cannot
be made to block by reusing that flag.

**The water rule on the shipped Elderglen map.** With deep ocean, ocean, lake and river blocking, and shallows,
reef and streams walkable:

| Check | Result |
| --- | --- |
| Landings, landmarks, sites, encounters and landmark pads reachable from the entry | 4 of 4, 3 of 3, 26 of 26, 14 of 14, 3 of 3 |
| Land cut off from the entry | 37 square units in 31 specks, the largest 15 square units; 0.01% of land |
| The same for a body of the game's size, 0.35, tested at tile centres | 22 square units in 10 specks |
| Entry and landings against the game's clear-landing test (a 0.45 body) | All pass. The nearest blocking water is 14 to 23 units away |
| Separate bridges | 33 |
| Wadeable stream reaches | 65 |
| Walk along a bank to the nearest bridge or stream, on stretches that have one | Median 15 units, 90th percentile 65, longest 146 |
| River tiles on a stretch with no bridge or stream | 28% |
| Land tiles that touch blocking water | 34,332, which is 2.1% of land |

Nothing a player needs is stranded. That is expected: the generator planned Elderglen's roads, sites and
landings with all water except streams blocking, and the decided rule blocks less than that. What changes in
play is that a river or lake becomes something to cross at a bridge or a stream, or to walk around. On 28% of
river tiles the stretch has no crossing at all, so the far bank is reached some other way; the first two rows
show that it always can be. Bank distances are counted in tile steps, so diagonal runs are slightly understated.

**How the game hosts Elderglen** (**Read**, game repo: `GameData/Worlds/elderglen-expanse.json`,
`GameData/README.md`, `.github/scripts/launch-elderglen.ps1`, `BulletHellServer/FixedOutworldDefinition.cs`,
`BulletHellServer/Program.cs`, `BulletHellBackend.Contracts/Content/WorldRegistryContent.cs`, `README.md`,
`BulletHellBackend/README.md`).

- Elderglen runs as a fixed outworld. Its manifest pins the archive by SHA-256 and the server refuses to start
  if the bytes differ. The server accepts `--fixed-outworld` only together with `--local-prototype`, which is
  for local Development.
- A fixed outworld has no registry epoch and no land ownership. Its parcels are prepared automatically, cached
  under a key that includes the archive hash, and shown read-only.
- The landmark pads were added the way decision 9 needs: a second archive with the same terrain and one more
  entry, and a new hash in the manifest. The game's notes say that change kept every parcel assignment and
  anchor.
- Epochs belong to worlds published through the backend's world registry, which is what staged releases and
  land ownership use. There a changed map needs a new epoch, and land does not carry over.
- The registry accepts a map of at most 262,144 tiles (512 x 512) with a tile of 1.5 to 8 units. A fixed
  outworld may have 2048 x 2048 tiles with a tile down to 0.5.

So Elderglen cannot be a registry world, and neither can the decided outworld: it has 2048 x 2048 tiles, 16
times the registry's limit. Decision 13 came from this.

**The world registry against generated worlds.** Run with the game's own code, called from a development build
of the game made on 2026-11-30, after the last change to the classes involved. The worlds are continents from
today's generator with the default profile at 2 units per tile: seeds 0 to 9 at 512 x 512, which is the largest
map the registry accepts, and seed 8128 at the decided 2048 x 2048.

| Check | Ten worlds at 512 x 512 | Decided size, 2048 x 2048 |
| --- | --- | --- |
| Registry reader (`WorldMapValidation.Read`) | Accepted, 10 of 10 | Rejected. Its expanded size is over 32 MiB, and the tile limit would stop it next |
| Fixed-outworld reader (`ReadFixedOutworld`) | Accepted, 10 of 10 | Accepted |
| Registry landing rule (`RequirePlacements`) on the generator's entry and landings | Pass, 10 of 10 | Pass |
| Registry parcels (`WorldMapValidation.Build`, geometry version 1), target 1125 tiles | Rejected, 10 of 10: 111 to 117 plots, of which 67 to 77 are disconnected | Refused: over the tile limit |
| Fixed-outworld parcels (`FixedOutworldGeometry.Build`, version 3), target 1125 tiles | Accepted, 10 of 10: 136 to 145 plots, all connected | Accepted: 1,861 plots, all connected |

The registry requires every plot to be one connected piece (`RequireGeometry`), and its preparation gives each
land tile to the nearest site in a straight line. Rivers, lakes and inlets cut those cells, so natural terrain
fails: more than half the plots were split in every world, at each of three parcel sizes. The fixed-outworld
preparation splits and absorbs fragments, and it accepted all eleven worlds. So the tile limit is not the only
thing between the registry and a generated world.

Parcel size on the decided world, with the fixed-outworld preparation:

| Target area | A typical parcel | Parcels | Time to prepare and validate |
| --- | --- | ---: | ---: |
| 977 tiles, which is Elderglen's parcel size in world units | 3,840 square units, about 62 units across | 2,090 | 148 s |
| 1125 tiles, the registry's default | 4,360 square units, about 66 units across | 1,861 | 134 s |
| 4096 tiles, the registry's maximum | 16,400 square units, about 128 units across | 530 | 45 s |

Elderglen has 155 parcels at the first target. The fixed path prepares parcels once and caches them beside the
archive. The registry rebuilds them whenever a map is validated or a server loads it, and compares fingerprints.

What else the registry requires (**Read**, game repo:
`BulletHellBackend.Contracts/Content/WorldRegistryContent.cs`, `BulletHellServer/WorldRegistryHost.cs`,
`BulletHellBackend/Data/ContentRepository.Worlds.cs`):

- Its parcel preparation refuses more than 2,048 plots, and more than 150,000,000 plot-to-tile comparisons,
  which is 35 plots on a 2048 x 2048 map.
- An epoch must name geometry version 1 and a target plot area of 64 to 4,096 tiles.
- Geometry is stored and fingerprinted as JSON with one number per tile.
- The registry cannot be switched on with fewer than two enabled worlds, and a host needs two to four
  available worlds in each context.
- An epoch lists 1 to 32 landings on safe ground and 1 to 16 required bosses, each on ground of high danger or
  above with clear tiles around it.

**Density at the decided scale with today's settings.** Continent seed 8128 at 4096 units, 2 units per tile:

| Regions | Site slots per region | Sites | Encounters | Screens per site | Screens per region |
| ---: | --- | ---: | ---: | ---: | ---: |
| 12 | 3 (the defaults) | 30 | 15 | 71 | 179 |
| 64 | 3 | 142 | 67 | 15 | 33 |
| 64 | 6 (both at their maximum) | 278 | 129 | 7.7 | 33 |
| 64 | 6, with site spacing halved to 24 units | 281 | 130 | 7.6 | 33 |

About 215 sites is within reach of today's settings. About 100 regions is not, because the profile allows at
most 64, and nothing today varies density from one region to the next. Each of these worlds took 6 to 8 seconds
to generate.

**Glacier in colder worlds.** Continent, 512 x 512, seeds 0 to 9. One biome id covers three things, and the
last three columns are shares of glacier tiles.

| Temperature bias | Glacier, share of map | Ice over sea | Frozen river | Land ice |
| ---: | ---: | --- | --- | --- |
| 0 (default) | 0% | None | None | None |
| -0.3 | 0.01% | None | All of it | None |
| -0.6 | 2.1% | 94% | 5% | Under 1% |
| -1.0 | 9.3% | 94% | 5% | 1% |

Glacier is almost entirely sea ice, so decision 11 is mostly about whether players can walk out onto a frozen
sea. You chose that they can.

### 10.2 Work each decision requires

In this repository:

| Work | For decisions |
| --- | --- |
| World size and tile size as explicit inputs, with the raster derived | 1, 2 |
| Two scale factors: map-relative for land shape and climate, world units for what a player walks past ([4.1](#41-the-recipe-is-not-resolution-independent)) | 2, 3 |
| River width by river size, in world units: streams 2, rivers 4 to 8, great rivers about 16 | 3 |
| The 16-unit river limit applied inside the road search, so a road routes upstream of a great river instead of the world being rejected | 3 |
| A relaxed cell rule, so the profile can carry the game's 0.35 player radius at 2 units per tile | 1 |
| Content budgets as densities, so regions and sites grow with the world: about one site per 10 screens on average at 4096 units. A density weight per region, so some regions are busy and some are wilderness. The region limit raised from 64 to at least 100 | 2, 10 |
| A traversal table in the catalogue. Shallow water, reef and glacier become walkable and slow in the generator; deep ocean, ocean, lake and river block | 6, 8, 11 |
| A packaging command that adds the traversal table to the Elderglen archive the game pins today (the one with the landmark pads) and leaves every other entry byte for byte as it is. The landmark pads were added by hand | 9 |
| Crossing spacing in the quality report: bank distance to the nearest bridge, ford or stream | 6, 9 |
| Today's landmass passes (land mask, elevation and sea level, with their seed offsets) kept selectable by version after they change. Elderglen's recipe scored beside new seeds when the next world is chosen | 12 |
| A curator able to choose more than one world. The registry needs at least two, so the next outworld needs a companion unless one already exists | 12, 13 |
| An epoch draft exported with each world: the landings, and boss sites that meet the registry's placement rule, so an operator starts from the generator's records | 13 |
| Parcels from the generator ([8](#8-world-management-features)) as the follow-on to grid cells: bounded by rivers, roads and region borders, and connected by construction | 13 |
| The obstacle pass, the collision plane and the object records ([5](#5-procedural-obstacle-placement)) | 7 |
| A catalogue folder with permanent ids, snapshotted into each archive | 8 |

In the game repository:

| Work | For decisions |
| --- | --- |
| Reveal and enemy disclosure defined as 40 world units, converted per map and capped at 20 tiles (`GameplayViewRules`, `ServerWorld.EnemyDisclosureDistance`, `PlayerFogState`, the `server.tileDiscoveryRadiusTiles` setting) | 4, 5 |
| Walk-only blocking: a tile that stops walking but not bullets or sight, and is not drawn as a wall | 6, 9 |
| Reading the traversal table from the archive; a world without one keeps today's rules | 6, 8, 9 |
| A rule for enemies and deep water: encounters with `AllowWater`, and enemy movement | 6, 9 |
| For Elderglen: the repackaged archive pinned in `GameData/Worlds/elderglen-expanse.json`, as was done for the landmark pads. Parcels are prepared again under the new hash; check that their assignments and anchors survive | 9 |
| A rule for a player whose saved position is in deep water, or belongs to the old archive, when Elderglen's archive changes | 9 |
| Reading the collision plane into `Obstacle` and `BlocksVision`; mapping archetype ids to art, with a fallback | 7, 8 |
| For the new outworld: a fixed-outworld manifest for local testing before release, a parcel area chosen for 2-unit tiles, and outworld detection that does not depend on "2048 x 2048 at 0.5" | 1, 2 |
| World registry reader: limits raised from 262,144 tiles and 32 MiB expanded to what the fixed-outworld reader already allows, 2048 x 2048 tiles and 128 MiB | 13 |
| World registry parcels that accept natural terrain at this size. The fixed-outworld preparation (geometry version 3) does; it needs to be allowed in an epoch, with plot-count and plot-area limits set for 2-unit tiles | 13 |
| Parcel geometry stored and verified as a compact artifact, as the fixed path does, instead of rebuilt at every validation and server start. Preparing about 2,000 parcels at this size took over two minutes | 13 |
| A second registry world in each context, and epoch terms for the new one: landings, required bosses, spawn and castle profiles | 13 |

The registry rows are the larger part of the game work. Each loaded world of this size holds 192 MiB of tiles
([3.3](#33-what-the-tile-size-costs)), and the registry wants two to four worlds per context, so the memory
per tile matters more than it did for one Elderglen.

Where the water block is tested matters. **Read**: `TileCollision` serves player movement, enemy movement, spawn
placement, the clear-landing test and parcel preparation. If walk-only blocking is added there, enemies stay out
of deep water and nothing spawns in it without further work. The cost is that the land tiles that touch blocking
water, 34,332 on Elderglen, stop counting as usable ground for parcels, so a parcel site or anchor can move.
Parcels on a fixed outworld are read-only, so that would move no ownership, but it is why the parcel check is in
the table. The row about saved positions is there because a player is admitted only if the saved position
matches the map fingerprint and is clear of collision (`ServerWorld.PrepareResourceAdmissionAsync`).

### 10.3 Still open

Nothing here is waiting on you. The four questions the first round left are decisions 9 to 12, and the
question that came out of recording them is decision 13.

Two things are to be settled when the work reaches them:

- **Parcel size on the next outworld.** Elderglen's parcel size in world units gives about 2,090 parcels where
  Elderglen has 155; the registry's largest gives about 530 ([10.1](#101-what-the-checks-found)). That is a
  question about the land economy more than about the map.
- **The next outworld's companion in the registry.** It can be a second generated world or one you already
  have. Elderglen's continent at the new scale and a new seed would make a pair.

Smaller points need no decision. Unless you say otherwise I will assume:

- Registry parcels come first from the game's fixed-outworld preparation, because it exists and accepted every
  world tried. Parcels from the generator follow.
- Enemies follow the same water rule as players, and an encounter marked `AllowWater` spawns only in shallows,
  reef and streams.
- Sites and landings are not placed on glacier. Roads may cross a frozen river.
- The density weight of each region is tuning, set when candidate worlds are compared.
- If the Elderglen playtest shows too few crossings, adding a ford or a bridge is a terrain change and one more
  pinned archive.

## 11. Appendix: measurements and limits

### 11.1 What was measured, and how

All runs were on Windows x64 with .NET 10 and 16 cores, in Release.

| Measurement | Input | Method |
| --- | --- | --- |
| Native against browser determinism | Shipped Elderglen archive | Read the archive, regenerate its options, compare fingerprints, every tile field and every binary entry |
| Map structure at gameplay scale | Shipped archive | Clearance of every third playable tile; 2,000 screen-sized windows centred on random playable tiles |
| Resolution dependence | Seeds 1337, 42, 8128; 512 to 4096 square | Terrain only, default options, biome shares of land |
| Biome coverage | Seeds 0 to 39, three shapes, 512 x 512 | Default options, share of land per biome |
| Blightlands threshold | Seeds 0 to 19, continent, 512 x 512 | Difficulty strength 0.85, 0.95 and 1.0; highest land danger and biome shares |
| Archive size | Shipped archive, 256 terrain chunks | Re-encode each chunk and deflate at the optimal level |
| Archive reproducibility | One 512 x 320 world; the Elderglen recipe | Export twice; export natively and compare with the browser export |
| Reader behaviour | One 512 x 320 archive | Edit the manifest or metadata in memory and read it back |
| Obstacle prototype | Shipped archive | Described in [5.4](#54-prototype-result) |
| Tile memory and wire size | Game `BulletHellCore.dll` | Allocate a 1024 x 1024 `TileWorld` and measure managed memory; serialize one `NetTile` |
| Building-block times | Shipped archive | Median of three runs of each public planner |
| Decided scale | Seeds 0 to 19, continent; ten mixed worlds | 2 units per tile at 1024, 2048 and 4096 units; acceptance, quality of accepted worlds and river runs |
| Sight cost on Elderglen | Game `BulletHellCore.dll`, shipped archive with landmark pads | `FieldOfView.ComputeVisibleTiles` at 20, 40 and 80 tiles from 13 eye positions, three runs each |
| River width on Elderglen | Shipped archive | Shorter of the east-west and north-south river runs through each river tile |
| Water rule on Elderglen | Shipped archive | Flood fill from the entry with deep ocean, ocean, lake and river blocked, for a point and for a 0.35 body at tile centres; whether every landing, landmark, site, encounter and landmark pad is reached |
| Crossings and landings on Elderglen | Shipped archive | Connected groups of bridge, river and stream tiles; breadth-first distance along river tiles and their banks to the nearest bridge or stream; distance from the entry and each landing to blocking water; land tiles with blocking water among their eight neighbours |
| Glacier prevalence | Seeds 0 to 9, continent, 512 x 512 | Temperature bias 0, -0.3, -0.6 and -1.0; glacier tiles split into below sea level, river flow, and the rest; shares averaged over the seeds |
| Density at the decided scale | Seed 8128, continent, 2048 x 2048 at 4096 units | Region count and site slots at their defaults and at their maximum |
| World registry against generated worlds | Continents exported by today's generator at 2 units per tile: seeds 0 to 9 at 512 x 512, seed 8128 at 2048 x 2048 | The game's `WorldMapValidation.Read`, `ReadFixedOutworld`, `RequirePlacements` and `Build`, and `FixedOutworldGeometry.Build` and `Validate`, called from the game's development build in `Library/LocalDevelopment/DevBuild/ServerTests`; geometry seed 1; target areas 977, 1125 and 4096 tiles |

The last eight rows were measured for the decisions in [section 10](#10-decisions): three after the first round
and five for the second.

The probe source is in a scratch folder outside both repositories:
`c:\Users\spagu\.copilot\session-state\0933a6f1-4d55-418b-b8de-e127364a0e47\files\pw-probe`. It contains three
small console projects: `Probe`, which references the generator; `TileMem`, which references the game's
`BulletHellCore.dll`; and `RegistryCheck`, which references three assemblies from the game's development build.
Build with `dotnet build Probe\Probe.csproj -c Release --artifacts-path <folder>` so that no output is written
into either repository. Copy it somewhere permanent if you want to keep it.

### 11.2 What I did not do

- I did not run the game, the Unity client or the atlas. Everything in [3.4](#34-consequences-in-the-game) is from
  code and documentation.
- I did not run the existing test suites or benchmarks.
- I read the generation, hydrology, gameplay and archive code in `ProceduralWorld.Core`, the documents and the
  benchmark, and the game's world, tile, visibility, archive and loader code. I searched but did not read all of
  the atlas rendering code (`WorldRenderer.cs`, `MapViewport.cs`), `Home.razor`, `world-canvas.js` or the test
  files.
- Determinism was checked for one world on two runtimes. Linux, ARM64 and other seeds are untested.
- The obstacle prototype used illustrative rules and round footprints. It shows that the approach is safe and
  cheap, not that those densities play well.
- The world-size rows for 2-unit tiles in [3.7](#37-world-size) are medians over continents only. Islands and
  archipelagos were tried twice each at 4096 units, and all four were rejected.
- [Section 10.2](#102-work-each-decision-requires) lists work the decisions imply. None of it is implemented or
  tested, including the 20-tile cap.
- The second-round checks are narrower than the first: one world for density and ten for glacier. I did not
  measure how much longer journeys become on Elderglen once deep water blocks, or whether its parcels come out
  the same.
- The registry check ran the game's map readers and parcel preparation as library calls, from a development
  build of 2026-11-30 that I did not rebuild, with one geometry seed and one world at the decided size. I did
  not run a game server, the backend or a registry publication, so how the game hosts worlds is otherwise read
  from its code and documents.
- Figures for other games in [3.5](#35-industry-norms) are from memory.
