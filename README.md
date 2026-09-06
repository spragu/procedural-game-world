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
- River carving via hydrology passes
- Radial danger field (strength, curve, zone irregularity) layered over terrain,
  climate, and biome choice
- Multiple view modes (biome, elevation, climate, danger), zoom levels, and
  per-tile inspection on hover
- Map sizes from 512×320 up to 4096×4096
- Per-call generation timings, pass progress, cooperative cancellation, and worker limits
- Versioned world fingerprints and fixed-seed regression tests
- Terrain-integrated safe landings, stone crossings, two approach routes, and landmark courts
- Physical player clearance, contiguous regions, spawn reservations, and gameplay inspection views

## Layout

| Project | Purpose |
| --- | --- |
| `src/ProceduralWorld.Core` | Generation, noise, biomes, hydrology, rendering. No UI dependencies. |
| `src/ProceduralWorld.Web` | Blazor WebAssembly front end (the atlas UI). |
| `src/ProceduralWorld.Host` | Minimal ASP.NET Core static host that serves the published client with the COOP/COEP headers WASM threads require. |
| `src/ProceduralWorld.Bench` | Repeated, fixed-seed benchmarks: generation/render timings and managed allocations. |
| `tests/ProceduralWorld.Core.Tests` | Input validation, seed replay, fingerprint, threading, and cancellation tests. |

## Requirements

- .NET 10 SDK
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

AOT makes a large difference: the interpreted development build can take about
10 s for even the default 512×320 world. On a 16-core development machine, the
threaded AOT build generated a 4096×4096 world in about 3.4 s.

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
```

The fast suite covers 24 terrain seeds across all three shapes, small/rectangular maps,
invalid options, disabled hydrology/danger, explicit field-wise fingerprints,
serial/parallel equivalence, cancellation, independent concurrent jobs, and
gameplay clearance, construction, routing, regions, spawn exclusions, and picking.
Tests requiring multiple workers are skipped on single-core environments.
The [validation workflow](.github/workflows/validate.yml) runs the suite and quick
terrain/gameplay benchmarks on Windows with .NET 10. Version-1 seed layouts are
not preserved; tests check current-version repeatability and gameplay invariants.
Native/WASM or cross-platform byte equivalence is not yet a guarantee.

### Gameplay quality

The atlas enables **Construct playable world** by default. Generation now shapes
terrain around a safe landing, broad road approaches, short river crossings, and
an open landmark court. The Gameplay, Regions, Clearance, Traversal, and
Reservations views expose the resulting spatial data.

```powershell
dotnet run --project src/ProceduralWorld.Bench -c Release -- --gameplay --quick
dotnet run --project src/ProceduralWorld.Bench -c Release -- --quality
```

`--gameplay` includes construction and gameplay rendering in timing/allocation
measurements. `--quality` measures 100 seeds per shape at 512x320 without silently
rerolling rejected layouts; add `--quick` for ten seeds per shape.

The Windows .NET 10 sweep of seeds 0-99 accepted 100/100 continents,
100/100 islands, and 92/100 archipelagos. Every accepted world passed final route
and arena clearance checks and had a river crossing. **Archipelago layout remains
experimental:** some seeds still fail the route requirements. These are
generation checks, not combat playtests or a guarantee for other profiles.

See [gameplay generation](docs/gameplay-generation.md) for the API, physical-scale
contract, measured limits, and the next improvements.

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

This is the first playable-world slice, not a complete MMO content generator.
Region-specific landmark families, stronger archipelago route planning, coherent
drainage, and engine-ready world archives remain future work.

## Notes

- Release builds enable `WasmEnableThreads`; the browser needs `SharedArrayBuffer`,
  which requires cross-origin isolation headers. Serving the published output from
  a plain static file server without those headers will fail to boot.
- The maximum heap is capped at 2 GB for compatibility with WASM helper modules;
  earlier runs observed roughly 535 MB of managed memory for a 4096x4096 world.
  Live previews and browser-side buffers add memory, so this is not a fixed budget.
- Generator passes, parameter ranges, and tuning interactions are documented in
  [docs/generator-parameters.md](docs/generator-parameters.md).
