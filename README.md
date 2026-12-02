# Procedural World Atlas

A procedural world-map generator written in C#, running entirely in the browser
via Blazor WebAssembly. It generates a continent surrounded by open ocean, with
climate bands, rivers, biomes, and a radial difficulty gradient that makes the
interior of the map more dangerous than the coast.

The generator is pure .NET — no shaders, no JS — and is AOT-compiled to
WebAssembly with multithreading enabled so large worlds stay interactive.

## Features

- Three landmass shapes: island, continent, archipelago
- Fractal + ridged noise terrain with coastline warping
- Latitude-driven temperature, moisture, and biome classification with soft
  transition bands between biomes
- Catchment-fed tributaries, river confluences, spill-contour lakes, and connected outlets
- Radial danger field (strength, curve, zone irregularity) layered over terrain,
  climate, and biome choice
- Multiple view modes (biome, elevation, climate, danger), bounded pan/zoom,
  and per-tile inspection on hover or tap
- Map sizes from 512×320 up to 4096×4096
- Per-call generation timings, pass progress, cooperative cancellation, and worker limits
- Versioned world fingerprints and fixed-seed regression tests
- Terrain-integrated safe landings, stone crossings, two approach routes, and landmark courts
- Four coastal player landings, a terrain-following regional circuit, and multiple inward roads
- Physical player clearance, contiguous regions, spawn reservations, and gameplay inspection views
- Regional discoveries, rare dungeon-entry anchors, and public-event sites outside protected roads
- Static encounter families, threat budgets, validated spawn points, and inspection overlays
- Hydrology view, size-sorted lake directory, and spill-outlet focus targets

## Layout

| Project | Purpose |
| --- | --- |
| `src/ProceduralWorld.Core` | Generation, noise, biomes, hydrology, rendering. No UI dependencies. |
| `src/ProceduralWorld.Web` | Blazor WebAssembly front end (the atlas UI). |
| `src/ProceduralWorld.Host` | Minimal ASP.NET Core static host that serves the published client with the COOP/COEP headers WASM threads require. |
| `src/ProceduralWorld.Tool` | Generate, export, validate, inspect, render, sweep, curate, and repack worlds. |
| `src/ProceduralWorld.Bench` | Repeated, fixed-seed benchmarks: generation/render timings and managed allocations. |
| `tests/ProceduralWorld.Core.Tests` | Input validation, seed replay, fingerprint, threading, and cancellation tests. |
| `tests/browser` | Dependency-free canvas drawing, frame-ordering, and input regression tests. |

## Requirements

- .NET 10 SDK
- Node.js 22 or newer to run the JavaScript regression tests
- For Release publishing, the WebAssembly AOT workload:

  ```powershell
  dotnet workload install wasm-tools
  ```

## Running

### Development (fast iteration, slow generation)

```powershell
dotnet run --project src/ProceduralWorld.Web
```

The development build uses the IL interpreter and a serial generator so it can
start reliably without WebAssembly worker threads. Use the small size preset
while iterating; use the Release path below for fast, parallel world generation.
Progress updates and the Cancel button are most useful in the threaded Release
build; the serial development runtime cannot process UI events while doing CPU work.

### Release (AOT-compiled, what you actually want)

```powershell
dotnet publish src/ProceduralWorld.Web -c Release -o publish-web
dotnet run --project src/ProceduralWorld.Host -- publish-web/wwwroot
```

Then open the URL printed by the host. The publish step is what fingerprints the
asset names into `index.html`, which is why the client is published separately
rather than referenced by the host.

AOT makes a large difference, but large watershed worlds still require substantial
CPU time and memory. Native generator-v7 measurements are about 18-19 seconds for
4096x4096 with gameplay on a 16-core development machine; browser timings differ.
See [watershed generation](docs/watershed-generation.md) for measured costs and limits.

### Benchmark

```powershell
dotnet run --project src/ProceduralWorld.Bench -c Release
```

Prints median generation and overview-render times, per-pass medians, managed
allocations, worker limits, and SHA-256 fingerprints for 512x320 through 4096x4096.
Each size gets a warm-up followed by three measured runs for each of seeds 1337,
42, and 8128. Repeated runs must produce the same fingerprint.

For a short check using 512x320, two seeds, and two measured runs:

```powershell
dotnet run --project src/ProceduralWorld.Bench -c Release -- --quick
```

Allocation totals include all managed generation threads, but exclude rendering
and fingerprinting. They are not retained memory or peak working set, and native
benchmark timings are not browser timings. Ctrl+C requests cancellation.

### Tests

```powershell
dotnet test tests/ProceduralWorld.Core.Tests/ProceduralWorld.Core.Tests.csproj -c Release
node --test tests/browser/world-canvas.test.mjs
```

The fast suite covers 24 terrain seeds across all three shapes, small/rectangular maps,
invalid options, disabled hydrology/danger, explicit field-wise fingerprints,
serial/parallel equivalence, cancellation, independent concurrent jobs, and
gameplay clearance, construction, routing, regions, spawn exclusions, and picking.
Watershed tests cover spill elevations, drainage conservation, confluences, ocean
connectivity, lake outlets, shallow-stream passability, and allocation regressions.
Two 4096x4096 cases also enforce the inward-progression checks, so the full suite
uses more memory and takes longer than a small-map-only test run.
Camera tests cover bounded full-resolution crops, overview fitting, letterboxing,
pan limits, and cursor-anchored zoom. JavaScript tests cover canvas budgets, stale
pixel transfers, pointer scaling, cancelled gestures, cleanup, and stale wheel input.
Tests requiring multiple workers are skipped on single-core environments.
The [validation workflow](.github/workflows/validate.yml) runs both suites and quick
terrain/gameplay benchmarks on Windows with .NET 10. Version-1 seed layouts are
not preserved; tests check current-version repeatability and gameplay invariants.
Native/WASM or cross-platform byte equivalence is not yet a guarantee.

### Atlas navigation

- **Camera and player scale** draws the game's default overhead camera rectangle and player collision circle at the pointer, in world units.
- **Import recipe** restores the recipe's full generation options. Select its override JSON at the same time if the recipe uses a sidecar. **Export recipe** saves the recipe that produced the displayed map.
- **Share link** encodes the current recipe in the URL. A recipe that uses an override file travels with that file.
- **Pin for comparison** keeps the current world's overview open beside the interactive map while you rebuild or load another world.

**Fit** shows the entire world; **Fit 1/2** reduces overview sampling detail.
The **1x**, **2x**, **4x**, and **8x** modes render a full-resolution crop instead
of enlarging the entire map or falling back to a sampled overview. The canvas and
RGBA crop are bounded to 1400 pixels per edge, independent of world size. This
bounds preview buffers, not generation memory or the cost of an overview render.

Drag with a mouse or one finger to pan a detail view. The drag previews the current
image; releasing it renders the newly visible tiles. Scroll or double-click to
zoom around the pointer. Focus the canvas to use arrow keys for panning, plus/minus
for zoom, and Home for Fit. Hover or tap to inspect a tile. Letterbox margins do
not select a tile.

Select a progression landmark, the entry coordinates, or a site in the directory
to center a detail view on it. View changes retain the current camera; rebuilding
returns to Fit. Resizing preserves the camera center where world-edge clamping
allows it. Rendering, input, and inspection share the displayed frame's crop and
scale, and stale asynchronous transfers cannot replace a newer frame.

### Gameplay quality

The atlas enables **Construct playable world** by default. Generation now shapes
terrain around a safe landing, broad road approaches, short river crossings, and
three progression landmarks ending at the dangerous interior. The main road no
longer favors a nearby moderate-danger court: it targets usable high-danger land
near the center. The Gameplay, Regions, Clearance, Traversal, and Reservations
views expose the resulting spatial data; Danger can also show roads and landmarks.

The route passes a **Wayfarer Gate**, **Resonance Terraces**, and the **Meridian
Heart**, each with its own paving pattern, protected entrances, and increasing
danger target. The atlas shows their levels and distances along the road, plus
the endgame's danger and distance to the map center. Map-size presets change raster
resolution; **World extent** controls physical size. The road aims inland at either scale.

```powershell
dotnet run --project src/ProceduralWorld.Bench -c Release -- --gameplay --quick
dotnet run --project src/ProceduralWorld.Tool -c Release -- sweep
```

`--gameplay` includes construction and gameplay rendering in timing/allocation
measurements. The tool's `sweep` command measures 100 seeds per shape at 512x320 without silently
rerolling rejected layouts; add `--quick` for ten seeds per shape.

The Windows .NET 10 sweep of seeds 0-99 accepted 100/100 continents,
100/100 islands, and 100/100 archipelagos with generator v7/layout v6.
Landing/court pairs are selected together, preferring broad approaches and trying
targeted crossing repairs before abandoning an interior court. Every accepted
world passed final route and arena clearance checks and contained all three
progression landmarks. Crossings are added where useful, not required on every
seed. Median endgame danger was about 0.83-0.84, with median center distances of
17-18 world units in a 1024-unit-wide world. These are generation checks, not combat
playtests or a guarantee for other profiles.

If an alternate approach fails, a bounded fallback can trial a short river bridge
that joins the blocked alternate-route components. Failed or cancelled trials
restore the terrain. The atlas reports placement attempts and route repairs, and
search storage is reused within each generation to reduce large-map allocations.

See [gameplay generation](docs/gameplay-generation.md) for the API, physical-scale
contract, measured limits, and the next improvements.

## Regional road network

The default playable world now includes four coastal landings, a closed regional
circuit around the core, and inward routes from its junctions. The main progression
road and its landmarks are retained. Ordinary regional roads remain exposed to
encounters; player landing pads and critical crossings are protected.

Use the Roads view, landing buttons, and road directory to inspect the network.
`GameplayWorld.Landings` and `RoadNetwork` publish the spawn locations and graph;
`Entry` and `Routes` retain the original single-entry/two-approach convenience API.
Set **Coastal landings** to **Single entry**, or `CoastalLandingCount = 0`, to disable
the added network. See [regional roads](docs/road-network.md) for the API, safety
rules, travel-balance bounds, and verification results.

## Generation API

`WorldGenerator.Generate(options)` remains available. Add a `GameplayProfile` to
`WorldGenerationOptions.Gameplay` to include playable-world construction; the
profile affects terrain and is part of world identity. `GenerateDetailed` also accepts execution settings,
progress, and cancellation and returns a `WorldGenerationResult` containing the
map, optional gameplay metadata, and that call's diagnostics. The atlas and benchmark use this per-call API
instead of shared `LastTimings` state.

`WorldFingerprint.Compute(map)` hashes the generator version, all generation
options, and explicitly encoded tile fields. It excludes execution settings,
timings, and struct padding, and does not allocate a second map-sized buffer.
The [generator documentation](docs/generator-parameters.md) includes an example
and the versioning/cancellation contract.

Optional content now gives the connected regions off-road discoveries, rare
dungeon-entry anchors, and public-event sites. The Sites view and site directory
inspect those locations; Encounters shows suggested spawn points and protected
approaches. Set **Sites per region** to zero to keep only the progression landmarks.

These are static world-generation outputs, not live battles or playable dungeon
instances. See [regional content](docs/regional-content.md) for placement rules,
encounter metadata, and measured density. Runtime encounters and authored building
assets remain future work.

The native command line and web atlas export engine-ready `.pworld` archives.
The native exporter accepts world dimensions and tile size in world units:

```powershell
dotnet run --project src/ProceduralWorld.Tool -c Release -- export world.pworld --world-size 4096x4096 --tile-size 2 --no-gameplay
```

This exports a 2048 by 2048 terrain raster. The legacy `--size` flag accepts
tile counts. Terrain-only recipes using `--size` use 2-unit tiles.

Successful CLI exports update `world-index.json` beside the archive. Each entry stores the
recipe, terrain fingerprint, content hash, archive SHA-256, quality report, and thumbnail.
Exporting to the same path updates its entry. Use `--index <file>` to group exports
from several directories in one index.

BulletHellGame loads a pinned Elderglen Expanse archive. Native generation
matched the browser-generated Elderglen terrain and binary layers for that
recipe. See the [determinism measurements](docs/world-generator-review.md#61-determinism).

The [Unity export and visual production plan](docs/unity-world-export-plan.md)
describes the shipped archive workflow and remaining visual milestones.

### Authored overrides

Set `overrideLayer` in a gameplay recipe to a JSON file relative to the recipe and
set `overrideSha256` to the SHA-256 of the file. Export the result with `--schema 2`.
The override pass applies rectangular biome paints, no-build reservations, obstacle
removals, obstacle placements, and pinned sites in that order. Coordinates are
zero-based gameplay tiles. Site radii are in world units. Obstacle removals identify
one existing object by its archetype and anchor tile. Placements use the tile center
and accept optional `scale`, `variant`, and `rotationDegrees`.

```json
{
  "version": 1,
  "paintBiome": [{ "bounds": { "x": 18, "y": 24, "width": 8, "height": 3 }, "biome": "grassland" }],
  "noBuild": [{ "x": 35, "y": 42, "width": 4, "height": 4 }],
  "placeObstacles": [{ "archetype": "roadside-milestone", "x": 50, "y": 82 }],
  "pinSites": [{ "name": "East Lookout", "kind": "discovery", "x": 79, "y": 42, "radius": 6 }]
}
```

The generation pass checks that routes, landings, approaches, and encounter spawns
remain usable. It rejects edits that cut off previously reachable land. No-build
cells are stored in the reservation plane and shaded blue in the Reservations view.

### World phases

Pass `--phase 0` for the original world or choose a blight phase from 1 to 8.
A recipe can store the same setting in its `phase` field. Each step expands from the
endgame landmark by one sixteenth of the shorter world side. Unreserved, compatible
land in the new band takes the Blightlands biome and its movement speed in the game.
The coastline, collision, roads, spawns and encounters keep their original layout.

```powershell
dotnet run --project src/ProceduralWorld.Tool -c Release -- export windward-3.pworld --recipe recipes/windward-reach.json --phase 3 --schema 2
```

## Watersheds

Drainage now follows a deterministic Priority-Flood surface, with catchment area
accumulated at tributary junctions. Deep depressions get lowered spill channels;
retained lakes occupy complete contours and drain through recorded outlets.
Boundary-connected ocean is distinguished from enclosed below-sea-level basins.
Shallow streams are wadeable, while larger rivers remain movement barriers.

The Hydrology view exposes stored channels even beneath constructed road surfaces.
Choose a lake in the directory and select an outlet coordinate to inspect its
downstream channel. `GenerateDetailed` returns sparse `Hydrology` metadata alongside
the map. This is static terrain construction, not a dynamic water simulation.
See [watershed generation](docs/watershed-generation.md) for the API and limitations.

## Notes

- Release builds enable `WasmEnableThreads`; the browser needs `SharedArrayBuffer`,
  which requires cross-origin isolation headers. Serving the published output from
  a plain static file server without those headers will fail to boot.
- The maximum heap is capped at 2 GB for compatibility with WASM helper modules.
  Drainage scratch layers, prior previews, and browser-side buffers add memory.
  Benchmark allocation totals are not peak or retained memory; use smaller worlds
  on constrained devices.
- Generator passes, parameter ranges, and tuning interactions are documented in
  [docs/generator-parameters.md](docs/generator-parameters.md).
