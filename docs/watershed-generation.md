# Watershed generation

Generator version 6 introduced connected drainage in place of independent river
walks and fixed-budget lakes. The current generator 7/layout 6 retains that drainage
and adds a [regional road network](road-network.md). Old seed layouts are intentionally
changed; repeatability within the current version remains tested.

## Drainage contract

1. Boundary-connected below-sea-level cells form the ocean. Enclosed low basins are
   not treated as salt water. Ocean distance is used for coastal climate and landings.
2. A Priority-Flood pass computes each land cell's lowest spill elevation. Every
   cell receives an acyclic downstream link: steepest descent where available,
   deterministic flood-parent links across flats. Catchment area accumulates in
   reverse processing order, conserving contributing cells at confluences.
3. A terrain-conditioning pass lowers outlet channels for deep depressions. Lakes
   may retain up to 0.012 raw elevation above their deepest bed, subject to their
   original spill level. Pits under 0.002 depth or under 16 reference-resolution
   cells are drained where possible. Channels never cut below the sea floor limit
   of `SeaLevel + 0.00003`; this avoids turning freshwater into a saltwater inlet.
4. Drainage is recomputed after conditioning. Lake cells are connected, equal-spill
   contour components, not a flood stopped after an arbitrary tile count. Their
   actual receiver exits are recorded, and every lake outlet adds a downstream
   channel. Some stepped or branching basins have multiple outlet cells.
5. Deterministically shuffled, spaced, moist highland candidates add headwaters up
   to `RiverCount`. A rejected source does not leave flow fragments. Tributaries
   join the shared graph and continue through lakes and existing channels to ocean
   outlets, or the map boundary in unusual configurations without an ocean rim.
6. Channel flow derives from catchment area normalized by the square of the
   map-relative scale. Wadeable streams are 2 world units wide. Ordinary rivers
   use 4, 6, or 8 units depending on catchment size, and the largest channels
   use 16. The generator converts these widths to tiles using the physical tile
   size. Beds receive shallow incision and minimum moisture, and final slopes
   are refreshed.

Elevation smoothing keeps the original 55% blend and uses a resolution-scaled box
kernel on larger maps. It reuses terrain scratch storage rather than allocating
another elevation layer. Without this, a one-tile filter left far more tiny basins
at high resolution and materially changed usable travel corridors.

Setting `RiverCount = 0` disables this pass, including its lakes and conditioning.
The setting counts selected headwaters, not all river branches: lake outflows are
additional and do not consume that budget.

## Published data

```csharp
using ProceduralWorld.Core.World;
using ProceduralWorld.Core.World.Hydrology;

WorldGenerationResult result = WorldGenerator.GenerateDetailed(new WorldGenerationOptions());
WorldHydrology? drainage = result.Hydrology;
if (drainage is not null)
{
    IReadOnlyList<WorldLake> lakes = drainage.Lakes;
    int junctions = drainage.Confluences.Count;
    int freshwaterTiles = drainage.RiverTiles + drainage.StreamTiles + drainage.LakeTiles;
}
```

`WorldHydrology` publishes headwater, mouth, and confluence positions; lake records;
ocean, river, stream, and lake tile counts; largest channel catchment; and the count
of basins whose spill terrain was lowered. `WorldLake` contains a deterministic ID,
an anchor tile within the lake, full tile count, surface elevation, and spill-outlet
coordinates. An anchor is not necessarily the lake's centroid or deepest tile.

These are pre-gameplay hydrology diagnostics. Bridge and road paving can replace
surface biomes, but stored tile flow is retained. Dense receiver, spill, catchment,
and lake-label arrays are generation scratch, not retained in the published map.
Tile elevation stores the terrain bed, not a second water-surface layer. Lake surface
elevation is available in the sparse records. Fingerprints include the changed
generator/layout versions and tile fields; they are not an archive of all metadata.

## Atlas inspection

Hydrology shows shallow streams in green, rivers in cyan, lakes in blue, frozen
channels in pale blue, and ocean in dark blue. Recorded channel flow remains visible
under constructed roads. Overview sampling preserves freshwater features and chooses
the strongest channel in a sampled block; picking uses the same representative tile.

The lake directory is sorted by descending area. Selecting a lake focuses its anchor
at detail zoom; selecting an outlet coordinate focuses the spill channel. Hover or
tap displays stored flow strength, terrain elevation, ocean distance, and traversal
information. Flow strength is a quantized relative index, not discharge in physical
units. The existing bounded camera applies to this view as well.

## Verification and cost

Tests cover artificial bowls and lowest saddles, flat and thin maps, catchment
conservation, deterministic receivers, ocean isolation, complete lake contours,
outlet-to-ocean continuity, passable streams, cancellation, rendering/picking, and
per-tile allocation regressions. The full suite includes two 4096x4096 progression
cases; it is no longer exclusively a small-map test suite.

Watershed-increment baseline (generator 6/layout 5), native Windows x64, .NET 10.0.8,
16 cores, default profile, two measured runs after
warm-up at 4096x4096:

| Seed | Generation | Hydrology | Total allocated | Headwaters | Lakes | Endgame danger | Center distance |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1337 | 16.0 s | 9.3 s | 1663 MiB | 42 | 289 | 0.835 | 41.3 units |
| 42 | 16.6 s | 9.2 s | 1661 MiB | 42 | 193 | 0.851 | 11.6 units |

Repeated maps had identical fingerprints. Both contained three progression landmarks
and six crossings. This is more CPU-intensive than the former stylized river pass.
Allocation totals include discarded scratch and all workers; they are not peak or
retained memory, and native timings are not browser timings. The browser's 2 GiB
heap ceiling remains relevant; smaller worlds are preferable on constrained devices.

In that generator-6 threaded Release Chromium preview, seed 1337 generated at 512x320 in
about 2.5 seconds and at 4096x4096 in 89.7 seconds, including 72.7 seconds in
hydrology. These are single browser observations, not benchmark medians. Cancelling
during the large hydrology pass kept the previous map and metadata intact. The
resulting large-world counts matched the native run; cross-runtime byte equality
is still not promised. Large-world browser latency remains an optimization target.

The fixed 300-world gameplay corpus at 512x320 accepted 100/100 of each shape.
See [gameplay generation](gameplay-generation.md#quality-corpus) for clearance,
progression, and acceptance limits. This is not a guarantee for arbitrary profiles.

## Limits

- This is static drainage and terrain conditioning, not rainfall simulation,
  sediment transport, erosion over time, flooding, or seasonally varying discharge.
- Drainage links use eight raster directions, so close-up channels can show grid
  alignment. Raster sizes can change basin topology even with scaled smoothing.
- The depth/area conditioning thresholds are internal authoring defaults, not new
  user-exposed water-balance settings. Very low basins can remain deeper where the
  sea-level floor prevents further incision.
- There is no river-distance ecology layer yet. Channel moisture is updated, but
  temperature is not rerun after incision and adjacent floodplains are not modeled.
- Gameplay validates dry travel, bridges, courts, and spawn reservations. It does
  not simulate swimming, water current forces, or projectile collision.
- Hydrology is global. Chunk-local generation, a versioned archive, retained water
  surface queries, and cross-runtime byte-equivalence guarantees remain future work.
