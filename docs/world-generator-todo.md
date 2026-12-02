# Procedural world generator: TODO list

A working checklist made from [world-generator-review.md](world-generator-review.md), reviewed 2026-12-01. The
review holds the evidence, the measurements and the reasoning. This file holds the work, cut into tasks that
can be finished one at a time.

Bracketed numbers such as [4.1] link to the review section a task comes from. "Decision 6" means row 6 of the
decision table in [section 10][10], repeated in short form [below](#decisions-the-tasks-rest-on).

The generator and game integration work is complete. P1-23 and P1-25 remain open for the
unrelated backend, provider and server integration baselines.

## How to use this list

- **Two repositories.** A task is in this repository, `procedural-game-world`, unless its title starts with
  **Game:** (`BulletHellGame`) or **Both:**. Read the game's `CLAUDE.md` before changing anything there.
- **Order.** Phases follow the order in [9.2]. Inside a phase, work from the top. A task is ready when every
  task on its "After" line is ticked, so work can overlap: track R and the game tasks P3-5 and P3-11 to P3-13
  need nothing from earlier phases.
- **Size.** One task is one change. If a task turns out larger, split it here before starting.
- **Finishing.** Tick the box when the "Done when" check passes, and add the commit after the title. Where a
  check asks for a result to be noted, write it under the task.
- **Changes output.** A task marked this way makes the generator produce different worlds. Bump the generator
  or layout version in the same change, or the pass version once P1-1 is done.
- **Pinned worlds.** Elderglen is pinned by hash. Nothing here reaches it except the repackaged archive in
  phase 3. Any change to a pinned world is a new archive with a new hash.
- **New findings** become new tasks at the end of the phase they belong to. Ids are never reused.

Checks to run before ticking a task:

```powershell
# procedural-game-world
dotnet test tests/ProceduralWorld.Core.Tests/ProceduralWorld.Core.Tests.csproj -c Release
node --test tests/browser/world-canvas.test.mjs
dotnet run --project src/ProceduralWorld.Tool -c Release -- sweep --quick

# BulletHellGame
dotnet build .\BulletHellGame.slnx --no-restore --verbosity minimal
dotnet run --project .\BulletHellServer.IntegrationTests
dotnet run --project .\BulletHellBackend.Tests
```

## Phases

| Phase | Ids | Outcome |
| --- | --- | --- |
| [0. Housekeeping and baseline](#phase-0-housekeeping-and-baseline) | P0 | A clean working tree and a recorded starting point |
| [1. Foundations](#phase-1-foundations) | P1 | Scale as an input, worlds that do not depend on resolution, a hardened archive |
| [2. Obstacles, first version](#phase-2-obstacles-first-version) | P2 | Rule-driven obstacles baked into the archive and read by the game as walls |
| [3. Contract](#phase-3-contract) | P3 | Blocking water rehearsed on Elderglen, sight limits in world units, schema version 2 |
| [R. World registry](#track-r-world-registry) | R | The game's registry can hold a generated 2048 x 2048 world. Runs beside phases 1 to 3 |
| [4. The 4096-unit outworld](#phase-4-the-4096-unit-outworld) | P4 | The next outworld chosen, exported, played locally and released |
| [5. Structure](#phase-5-structure) | P5 | Cliffs, layout archetypes, regions that follow the land, templates |
| [6. Scale and semantics](#phase-6-scale-and-semantics) | P6 | A coarse simulation grid; low obstacles, concealment and hazards |
| [7. Tooling](#phase-7-tooling) | P7 | Command-line tool, diff, override layer, world index, atlas tools, world phases |
| [Backlog](#backlog) | B | Review items outside its suggested order |

## Decisions the tasks rest on

Made on 2026-12-01 and recorded in [section 10][10]. They are constraints, not tasks.

| # | Decision |
| --- | --- |
| 1 | The next outworld uses 2-unit tiles, like dungeons, hubs and arenas. Elderglen stays at 0.5. |
| 2 | It is 4096 units on its long edge, which is 2048 x 2048 tiles. |
| 3 | River width follows river size, in world units: streams 2, most rivers 4 to 8, a few great rivers about 16 that roads cross upstream. |
| 4 | Reveal and enemy disclosure are defined in world units in the game. |
| 5 | Those limits are capped at 20 tiles per map, so Elderglen keeps its 10-unit radius. |
| 6 | Deep ocean, ocean, lake and river block walking. Shallow water, reef and streams slow it. |
| 7 | Blocking obstacles are baked into the archive by the generator. |
| 8 | The content catalogue lives in this repository, with a snapshot inside each archive. |
| 9 | Elderglen gets the water rule too, as a new pinned archive with unchanged terrain. |
| 10 | Site density varies by region and averages about one site per 10 screens: about 215 sites in about 100 regions. |
| 11 | Glacier stays walkable and slow. |
| 12 | Elderglen's continent stays a candidate for the next outworld, so today's landmass passes stay selectable. |
| 13 | The next outworld is released through the world registry, whose limits rise to 2048 x 2048 tiles. |

## Phase 0: Housekeeping and baseline

A clean working tree and a known starting point. Nothing here changes generated output.

- [x] **P0-1 Commit the pending atlas export and import work.** `df123e4` Ten modified files, about 435 added lines,
  uncommitted since September.
  - Done when: `git status` shows none of them as modified, and both test suites pass.
  - Review [7.6].
- [x] **P0-2 Clear the untracked files.** `2e0d1a3` Add `publish-webc/` (94 MB) to `.gitignore`, which covers only
  `publish-web/`. Commit or delete `docs/bullet-hell-mmo-world-streaming-implementation-plan.md` and
  `global.json`. Commit the review and this list.
  - Done when: `git status` lists no untracked files.
  - Review [7.6]. `global.json` is not in the review; it was untracked when this list was written.
- [x] **P0-3 Move the unrelated documents out.** `69618b3` `docs/meal-plan.md` and `docs/meal-preferences.yaml` are
  tracked and have nothing to do with the project.
  - Done when: `git ls-files docs` lists neither.
  - Review [7.6].
- [x] **P0-4 Keep the measurement probe.** `dc176f5` The review's numbers came from three console projects, `Probe`,
  `TileMem` and `RegistryCheck`, in a scratch folder:
  `c:\Users\spagu\.copilot\session-state\0933a6f1-4d55-418b-b8de-e127364a0e47\files\pw-probe`. Copy it
  somewhere permanent. Many checks below repeat its measurements.
  - Done when: `dotnet build Probe\Probe.csproj -c Release --artifacts-path` with a folder outside both
    repositories succeeds from the new place.
  - Review [11.1].
- [x] **P0-5 Record a baseline.** `3cecaad` Run both test suites and the benchmarks (`--quick`, `--gameplay --quick`
  and `--quality`) once. The review ran none of them.
  - Done when: the results are noted here, and each failure is a new task in this phase.
  - After P0-1. Review [11.2].
  - Baseline on Windows x64, .NET 10.0.12, Node 24.19.0, generator v7, gameplay layout v6 and fingerprint v4.
    Core tests passed 452/452 and browser tests passed 15/15.
  - 512 x 320 generation medians for seeds 1337 and 42 were 172.6 and 115.2 ms with `--quick`
    and 384.1 and 221.1 ms with `--gameplay --quick`. Managed allocations were 13.68 and 13.41 MiB
    without gameplay and 24.77 and 22.85 MiB with gameplay.
  - `--quality` accepted 100/100 worlds for each shape. Median connected walkable land was 98.9%
    for islands, 99.7% for continents and 90.1% for archipelagos. Minimum route and arena clearance
    were 5 and 25 world units across all shapes. `--quality --quick` accepted 30/30 worlds.
- [x] **P0-6 Refresh the documents that have drifted.** `99428f6` `docs/unity-world-export-plan.md` describes
  `WorldArchiveLoader`, `ImportedWorld`, `WorldPalette`, `WorldMapVisualizer` and `WorldImportEditor`, none of
  which exist in the game, and a 512 x 320 reference world where the game ships 2048 x 2048. `README.md`
  still lists engine-ready archives as future work. Add what [6.1] measured: the browser and native builds
  produced an identical Elderglen. That is evidence for one world, not yet a guarantee.
  - Done when: neither document names a type that does not exist or calls shipped work future work.
  - After P0-1. Review [6.1], [6.4].

## Phase 1: Foundations

Everything later builds on these. The first three tasks come first, so that changes to output are recorded,
older archives keep verifying and Elderglen's continent stays repeatable.

### Versions first

- [x] **P1-1 Record pass versions in the manifest.** `cc0b08d` Give every generation pass a name and a version, and
  write the list into the archive manifest. One generator version number then stops having to describe
  everything.
  - Done when: an exported manifest lists each pass with its version, and a manifest without the list still
    reads.
  - Review [7.1].
- [x] **P1-2 Record and honour the fingerprint format.** `a64412a` Adding any generation option changes the fingerprint
  layout today, so every older archive would fail verification. Record which format an archive uses and
  verify with that format.
  - Done when: the pinned Elderglen archive still verifies after an option is added. P1-4 adds the first.
  - Review [6.2].
  - The pinned landmark-pads archive verified as format 4 before and after P1-4 added the physical-size option.
- [x] **P1-3 Guard Elderglen's continent.** `c27694b` Add a test that regenerates Elderglen's recipe and compares the
  output of the land mask, elevation and sea level passes with a stored hash. From here on, a change to one
  of those passes or to its seed offsets is a new pass version, and today's stays selectable.
  - Done when: the test passes on today's code and fails when a landmass constant is edited.
  - After P1-1. Review [7.1], [10.2]. Decision 12.
  - Changing the mask seed offset from 101 to 102 failed the hash comparison. The original offset passed.

### Scale as an input

- [x] **P1-4 Make world size and tile size the inputs.** `dd566a7` In `WorldGenerationOptions`, the export command and
  the manifest, state the world size in units and the tile size, and derive the raster. A terrain-only export
  must stop borrowing an extent of 1024.
  - Done when: 4096 units at 2 units per tile gives 2048 x 2048 tiles, the manifest records both, and
    existing recipes produce the same tiles.
  - After P1-2. Review [3.6] item 1, [6.4]. Decisions 1 and 2.
  - A native terrain export at 4096 by 4096 units and 2 units per tile verified at 2048 by 2048 tiles, with all dimensions recorded in the manifest.
- [x] **P1-5 Atlas presets in world units.** `e239d50` A preset reads "4096 units at 2 units per tile", not
  "2048 x 2048". Choosing a larger map grows the world instead of shrinking the tile, and the tile size shows
  before generation. Add movement speed and route width beside extent, player radius and arena radius.
  - Done when: no preset changes the tile size as a side effect.
  - After P1-4. Review [3.2], [3.6] item 1, [3.7].
  - Headless Edge confirmed all six presets preserved the selected tile size. A custom 128 by 96-unit world exported as 32 by 24 tiles at 4 units per tile.
- [x] **P1-6 Relax the cell rule.** `f9be63b` `GameplayProfile.GetScale` rejects any tile larger than twice the player
  radius, so radii of 0.5 and 0.35 fail at 2 units per tile. The clearance model works for larger tiles. Tie
  the rule to route width instead.
  - Done when: a test accepts radii 0.5 and 0.35 at 2 units per tile.
  - Review [3.6] item 6. Decision 1.
- [x] **P1-7 Add the shared scale file.** `218c31a` One small file with the game's real values: player radius 0.35,
  movement speed 4 to 10, camera footprint 42 units deep and 74.7 wide at 16:9, enemy acquire range 14 and
  fire range 10, enemy bullet radius 0.2 and lifetime 4 s. The generator derives road width, court size,
  obstacle gaps and safe radii from it. Today's defaults are radius 1.0 and speed 6. Choose where the file
  lives so that both projects can read it.
  - Done when: the default profile is built from the file.
  - After P1-6. Changes output. Review [3.7].
  - The shared source is `catalogue/gameplay-scale.json`. Gameplay layout v7 uses a 0.35-unit body radius and estimates travel at the 7-unit/s midpoint.
- [x] **P1-8 Game: agree with the scale file.** Game `ef2a2873` The same values live in `ProjectileRules`, `ActorRules`,
  `GameplayViewRules` and `SPAWN_DIRECTOR.md`. Make the game the file's second reader, or add a check that
  fails when the two disagree.
  - Done when: changing a value on one side only fails a check.
  - After P1-7. Review [3.7].
  - The matching file passed. Changing only the generator player radius or only the game acquire range produced the expected failure.

### Resolution independence

- [x] **P1-9 Name the two scale factors.** `babd01f` Map-relative, `max(width, height) / 512`, for the shape of the
  land and the climate across it. World units, 2 divided by the tile size, for anything a player walks past.
  The two are equal at an extent of 1024, which is why one `resolution` value has served so far. Keep every
  existing use on the map-relative factor for now.
  - Done when: both exist under those names and no fingerprint changes.
  - Review [4.1].
- [x] **P1-10 Fix the classifier's units.** `fac89de` In `BiomeClassifier`, the slope thresholds 0.055, 0.02 and 0.025
  are elevation change per tile, and `coastReach` is at most about 6.8 tiles. Multiply slope by the
  map-relative factor and measure beach depth in world units.
  - Done when: a new test finds the coastal band and rocky shore shares of land within a tolerance at 512,
    1024 and 2048 tiles for a fixed extent. Today the band falls from 7.9% to 2.4% and rocky shore vanishes.
  - After P1-9. Changes output. Review [4.1], [7.5].
  - At 512, 1024 and 2048 tiles the coastal share was 7.89%, 8.04% and 8.06%. Rocky shore was 0.246%, 0.250% and 0.251%.
- [x] **P1-11 Convert the moisture rates.** `63a3561` In `WorldGenerator.BuildMoisture`, the inland drying
  (`carry -= 0.0009f`), the relaxation (`Lerp(carry, 0.55f, 0.006f)`), the ocean recharge, the coastal
  humidity falloff (`MathF.Exp(-shore[i] * 0.055f)`) and the three-by-three smoothing passes all work per
  tile. Convert them with the map-relative factor.
  - Done when: the test from P1-10 also holds for forest, marsh and badlands. Today forests run from 8.0% to
    9.1% of land and marsh from 0.08% to 0.73% across those sizes.
  - After P1-9. Changes output. Review [4.1].
  - Across the three resolutions, forests covered 8.01–8.22%, marsh 0.083–0.105% and badlands 2.95–2.98% of land.
- [x] **P1-12 Size rivers in world units.** `c353654` `HydrologyPlanner` sizes channels from the raster. Set the width
  from river size with the world-unit factor: streams 2 units, most rivers 4 to 8, a few great rivers
  about 16.
  - Done when: a new test finds the same river widths in world units at 1024, 2048 and 4096 units, all at
    2 units per tile. Today the median east-west run is 2, 8 and 16 units.
  - After P1-9. Changes output. Review [4.1], [10.2]. Decision 3.
  - At all three extents, the median shorter-axis run was 2 units for streams and 8 for rivers.
  - The existing road search rejected 5 of 30 quick-sweep worlds and failed 16 core tests at its post-planning crossing limit. P1-13 moves that limit into the search.
- [x] **P1-13 Route roads around great rivers.** `812be88` `RoadNetworkConstruction` and `CrossingPlanner` limit a
  river run and a bridge span to 16 world units, but only after the roads are planned, so one long crossing
  rejects the whole world. Apply the limit inside the road search, so a road crosses upstream instead.
  - Done when: no continent from seeds 0 to 19 at 4096 units and 2 units per tile is rejected for "a regional
    road would require an excessively long river crossing". Today 15 of 20 are.
  - After P1-12. Changes output. Review [10.1], [10.2]. Decision 3.
  - All 20 continents at 4096 units and 2 units per tile were accepted. All 466 core tests, 15 browser tests and 30 quick-sweep worlds passed.

### Biome variety

- [x] **P1-14 Measure the danger-biome lines from the strength.** `f83fb55` `BiomeClassifier` puts the Blightlands line
  at `1 - 0.16 * DifficultyStrength`, and `BuildDanger` multiplies danger by the same strength, so at the
  default of 0.85 no land can reach the line. Compare `danger / strength` with the lines, or scale the lines.
  Better still, give these biomes area targets: the top 4% of land by danger is Blightlands, the next 6%
  volcanic or ash.
  - Done when: Blightlands covers at least 0.5% of land in each of the 120 worlds measured in [4.2]. Today
    it does in 21.
  - Changes output. Review [4.2] fix 1.
  - All 120 worlds reached the 4% Blightlands target within one tile. The additional volcanic and ash share reached 6% within one tile.
- [x] **P1-15 Calibrate climate by percentile.** `b422bcc` Remap land temperature and moisture so each world spans the
  whole Whittaker diagram, the way `CalibrateSeaLevel` already calibrates elevation. Today desert needs
  moisture under about 0.19 against a floor near 0.20, and rainforest needs warm land above 0.72 to 0.78,
  which the default climate rarely produces.
  - Done when: a new biome-coverage test over 40 seeds per shape at 512 x 512 finds no natural land biome
    missing from every world. Today desert, glacier and rainforest are.
  - Changes output. Review [4.2] fix 2, [7.5].
  - The 40 worlds for each shape collectively contained all 20 natural land biomes. Peak glacier coverage was 0.588% for islands, 0.861% for continents and 0.496% for archipelagos.

### Archive

- [x] **P1-16 Deterministic archive bytes.** `3359072` Write JSON with a fixed line feed, and zip entries in a fixed
  order with a fixed timestamp. The game pins archives by file hash, and today the pinned file cannot be
  reproduced from its recipe.
  - Done when: a test exports the same world twice and the two files are identical byte for byte.
  - Separate native exports of seed 1337 at 1024 by 640 units and 2 units per tile both had file SHA-256 `BAF57771F8154F8DB7A7FB50B933FE88756B6BD986909A397B5AB411B02080AD`.
  - Review [6.1].
- [x] **P1-17 Verify the content hash on read.** `dca46dd` The writer computes `contentHash` and no code compares it.
  `VerifyIntegrity` is optional and checks only the terrain fingerprint, so edited gameplay metadata passes.
  - Done when: reading an archive whose landmark was renamed and moved fails.
  - After P1-16. Review [6.2].
  - Renamed and moved landmark data was rejected with chunk checks enabled and disabled. The pinned Elderglen archive passed both content and terrain verification.
- [x] **P1-18 Make the reference reader strict.** `d5e3d5e` Move the game's preflight checks
  (`WorldMapValidation.ReadBounded`) into `WorldArchiveReader.Read`: bounds, exact coverage, overlap, and
  sizes before allocating. Throw `InvalidDataException` for every malformed input. Remove
  `WorldArchiveReadOptions.LoadAllChunks` or give it an effect; callers set it and nothing reads it.
  - Done when: tests cover a missing chunk, a chunk that crosses the right edge, a chunk far outside the map
    and two overlapping chunks, and each throws `InvalidDataException`.
  - Review [6.2].

### Tests and CI

- [x] **P1-19 Golden fingerprints on three runtimes.** `72b7b80` Add Linux to `.github/workflows/validate.yml`, and
  check golden terrain fingerprints and content hashes on Windows, Linux and the browser build.
  `ExportDeterminismSameWorldProducesSameContentHash` exports twice in one process, so it cannot see a
  platform difference. Nine lines call `MathF.Pow`, `MathF.Exp`, `Math.Atan2`, `Math.Sin` or `Math.Cos`;
  replace them only if a platform disagrees.
  - Done when: CI fails if any of the three produces a different fingerprint or content hash for a golden
    world.
  - Checked: Windows, Linux and the published WebAssembly atlas exported the same pinned fingerprint and
    content hash. No math changes were needed.
  - After P1-16. Review [6.1], [7.5].
- [x] **P1-20 Make the staged-archive test real.** `1efa190` `VerifyIntegritySucceedsOnExistingStagedWorldArchive`
  returns early when its file is missing, and the file is under an ignored folder, so in CI it passes without
  testing anything. Generate the fixture in the test, or mark the test skipped.
  - Done when: the test verifies an archive or reports as skipped.
  - Checked: the test generates a temporary archive and reads it through the file reader. The targeted run passed.
  - Review [7.5].
- [x] **P1-21 Make the quality sweep a gate.** `e5a0a67` Give the reporting command thresholds.
  - Done when: `--quality` exits with an error when a threshold is missed, and CI runs it.
  - Checked: the full sweep accepted 100/100 islands, 98/100 continents and 98/100 archipelagos against
    the 95% per-shape threshold. All accepted worlds met route clearance, arena clearance, landmark and
    landing minimums. The quick sweep accepted 30/30. An isolated threshold mutation exited with status 1.
  - Review [7.5].

- [x] **P1-22 Game: fix the standard Unity solution build.** Game `56ce0cbe` The installed editor references both the
  System.Memory shim and netstandard 2.1. The existing `Span<int>` use in `TileWorldRenderer` fails with
  CS0433. Aliasing the shim in a temporary MSBuild target made the Unity project compile.
  - Done when: the documented solution build succeeds without a local reference override.
  - Checked: the full solution built with the checked-in target and zero errors. The existing
    `SyncUnityClient=false` switch kept the build from writing Unity runtime assets.

- [ ] **P1-23 Game: restore a passing backend validation baseline.** The default backend suite reported
  506/516 passing tests, with release cache coalescing, staged release measurement and pacing failures. State tests
  also require the disposable provider fixture from `.github/scripts/validate.ps1`. With that fixture, the state-store lane passed 164/185 and the production-security lane passed 1/1.
  - Done when: the backend default and provider lanes both pass using the documented test setup.
  - The unrelated game-system failures are deferred by request. Generator work can continue independently.
  - [x] Stabilize the cache coalescing assertion. Game `b7c2ebf5` checked read counts after all callers
    completed. The targeted cache case passed 25 consecutive runs, and the lane-selection test passed.
  - [ ] Diagnose and repair the other default-lane failures.
  - [ ] Diagnose and repair the provider-lane failures against the disposable fixture.

- [x] **P1-24 Game: reconcile the Elderglen parcel geometry baseline.** Game `3e3d3437` The fixed-outworld integration filter
  passed 11/12 tests. Its pinned Elderglen geometry fingerprint assertion failed while the version 1 archive
  still verified in the generator.
  - Done when: the original fixed-outworld archive and parcel geometry pass the game's frozen baseline test.
  - Checked: 12/12 fixed-outworld integration tests passed. The frozen test now selects the original archive.
    The active manifest continues to select the separately pinned landmark-pad revision.

- [ ] **P1-25 Game: restore the server integration baseline.** The full integration suite passed 800/826.
  Failures included release balance, authored combat timing and portal admission.
  - Done when: the full server integration suite passes.
  - After P1-23 and P1-24.
  - The unrelated game-system failures are deferred by request.

## Phase 2: Obstacles, first version

Rule-driven obstacles, placed by the generator and read by the game as walls. The prototype in [5.4] placed
1,910 obstacles on Elderglen in 0.3 s with no tile cut off. This phase turns it into a pass.

### Groundwork

- [x] **P2-1 Split gameplay construction into passes.** `1311891` `GameplayPlanner.Build` was one method of about 360
  lines with nested local functions. Make a pass a first-class thing with a name, a version, declared inputs
  and outputs, and its own seed stream. Obstacles, and later cliffs and hazards, each slot in at one point.
  - Done when: the existing steps run as passes and no fingerprint changes.
  - Checked: all 26 golden archive payload entries were byte-identical, with the same fingerprint and
    content hash. The manifest records the five gameplay pass versions. Core passed 478/478, browser
    passed 15/15, and the quick quality sweep accepted 30/30.
  - After P1-1. Review [7.1].
- [x] **P2-2 Widen the reservation flags.** `fd86be1` `GameplayReservation` was a byte and used all eight bits.
  - Done when: there is room for an obstacle keep-out flag, and archives still round-trip.
  - Checked: both readers round-tripped the ninth bit. The compact golden archive stayed byte-identical,
    and original Elderglen still verified. Core passed 480/480, browser passed 15/15, and quick quality accepted 30/30.
  - Review [7.3].

### Catalogue

- [x] **P2-3 Start the catalogue folder.** `a91f275` Obstacle archetypes as files in this repository. The file name is
  the id and is never renamed. Fields: footprint in world units, collision class (solid, low, concealment,
  hazard, cosmetic), height class, tags, variant count, rotation rule.
  - Done when: the `obstacles/oak.yaml` example in [5.2] loads, and an invalid file is rejected by name.
  - Checked: oak loaded with the reviewed values. Malformed YAML and invalid footprints reported the
    filename. Core passed 484/484, browser passed 15/15, quick quality accepted 30/30, and Web Release built.
  - Review [5.2], [7.2]. Decisions 7 and 8.
- [x] **P2-4 Scatter rules as data.** `876057d` Biomes, optional region theme and danger range, a weighted archetype
  list, minimum spacing in world units, a patch noise that makes groves and clearings, and limits on slope,
  moisture and distance to water or roads.
  - Done when: the `scatter/temperate-forest.yaml` example in [5.2] loads.
  - Checked: both example layers loaded with the reviewed values. Optional filters parsed and an unknown
    archetype was rejected by filename. Core passed 486/486, browser passed 15/15, and quick quality accepted 30/30.
  - After P2-3. Review [5.2].

### Placement

- [x] **P2-5 Keep-out field.** `2777d4d` Mark every reserved tile (roads, courts, landings, crossings, entrances,
  sites, no-spawn areas) and compute its distance field. Obstacles stay a margin beyond it; the prototype
  used 2 units.
  - Done when: a test finds no placeable tile inside the margin.
  - Checked: every reservation flag contributed to the field, and no footprint could enter the two-unit
    margin at 0.5, 1, or 2 units per tile. Golden hashes matched. Core passed 490/490, browser passed 15/15,
    and quick quality accepted 30/30.
  - After P2-2. Review [5.3] step 1.
- [x] **P2-6 Candidates from hashes.** `eb927c3` For each rule, lay a grid of cells one spacing wide in world
  coordinates. Each cell yields at most one candidate whose position, size, variant and acceptance come from
  a hash of the world seed, the rule and the cell: no shared random stream, no dependence on the raster. A
  candidate survives if the patch noise at its position, sampled in world units, passes the rule's coverage
  and the local biome, slope and moisture match.
  - Done when: a test gets the same candidates whatever order the cells are visited in.
  - Checked: forward and reverse sweeps matched candidate-for-candidate, while another seed differed.
    Terrain and distance filters rejected ineligible candidates. Core passed 492/492, browser passed 15/15,
    and quick quality accepted 30/30.
  - After P2-1 and P2-4. Review [5.3] steps 2 and 3, [7.3].
- [x] **P2-7 The gap rule.** `a081b68` Accept a candidate only if every blocker of any kind, including water, the map
  edge and other obstacles, is at least a gap `G` from its footprint. `G` is at least twice the radius of the
  largest actor that must pass, plus two tiles; the prototype used 3 units. Commit largest first. The pass
  runs after roads, sites and encounters are planned and before the final traversal, regions and validation.
  - Done when: placed obstacles block in the traversal map, and a test finds none closer than `G` to another
    blocker.
  - Checked: a synthetic placement verified gap distances and largest-first ordering. The golden recipe
    placed 107 forest obstacles on 281 tiles. Windows, Linux and the published WebAssembly atlas agreed
    on the layout v9 hashes. Core passed 496/496, browser passed 15/15, and quality accepted 296/300.
  - After P1-7, P2-5 and P2-6. Changes output. Review [5.3] steps 4 and 5.
- [x] **P2-8 Validate placement independently.** `981a148` A separate step that knows nothing about how placement was
  done: every previously playable tile that still fits an actor is still reachable, every road step keeps its
  clearance, every spawn point is free.
  - Done when: it runs on every generated world and finds nothing, as the prototype did: no tile cut off at
    radius 1.0 or 0.35, no road tile below clearance, no spawn point obstructed.
  - Checked: the separate pass rejected a deliberately severed route for both actor radii. It passed the
    30-seed quick sweep and a 2048 × 1280 world at 0.5 units per tile. Golden hashes matched, and core
    and browser passed 499/499 and 15/15.
  - After P2-7. Review [5.3] step 6, [5.4].
- [x] **P2-9 Fairness rules.** `8b6604d` No obstacle touches another only at a corner, because the game treats a
  diagonal pinch as closed for walking and for sight. No sight-blocking obstacle within a set distance of a
  landing or a court entrance. A cap on obstacle coverage per danger tier, so starter areas stay open.
  - Done when: each rule has a test.
  - Checked: corner contact, 12-unit sight clearance and per-tier caps had dedicated tests. The Safe cap
    starts at 0.5% of playable tiles. Golden hashes matched, core passed 502/502, browser passed 15/15,
    and quick quality accepted 30/30.
  - After P2-8. Changes output. Review [5.3].
- [x] **P2-10 Structures.** `0ce7fe8` Small tile templates of obstacle and open cells (broken wall, stone circle,
  pillar ring, fallen log cluster), placed as one compound object and committed before scatter. A structure
  that forms a wall on purpose needs a local connectivity check; the bridge planner has that pattern.
  - Done when: a world with structures passes P2-8.
  - Checked: the local flood rejected a sealed courtyard and accepted one with an opening. The golden
    world included a fallen-log cluster and passed final obstacle validation. Its hashes matched on Windows,
    Linux and the published atlas. Core passed 504/504, browser passed 15/15, and quick quality accepted 30/30.
  - After P2-8. Changes output. Review [5.2], [5.3].
- [x] **P2-11 First catalogue content.** `3b62e62` Archetypes and scatter rules for forest, shore and road, using art
  the client already has: mossy boulders, driftwood rocks, a monolith, an archway and a milestone.
  - Done when: a generated world has obstacles in those biomes and passes P2-8.
  - Checked: the golden world passed obstacle validation with 104 forest props, 42 driftwood-rock
    placements on shores and eight roadside landmarks. Windows, Linux and the published atlas hashes
    matched. Core passed 505/505, browser passed 15/15, and quick quality accepted 30/30.
  - After P2-8. Changes output. Review [5.5].

### Output

- [x] **P2-12 Bake the collision plane.** `357d80f` An optional archive entry of one byte per tile: walking, bullets,
  sight, plus spare bits. An existing reader ignores it.
  - Done when: an archive with the plane round-trips, and the game's current reader still loads it.
  - Checked: all 163,840 plane bytes round-tripped, including 386 walking blockers. Truncated and edited
    planes were rejected. The current game reader and the pre-plane reference reader both loaded the
    archive. Windows, Linux and WebAssembly matched the collision digest. Core passed 507/507, browser
    passed 15/15, and quick quality accepted 30/30.
  - After P2-7. Review [5.6]. Decision 7.
- [x] **P2-13 Obstacle view in the atlas.** `0f7c0c0` Show placed obstacles and the keep-out field.
  - Done when: both are visible in the atlas for a generated world.
  - Checked: headless Edge rendered both legend colors and the screenshots showed both overlays. The
    overview test retained individual blocking tiles. Core passed 508/508, browser passed 15/15, and quick
    quality accepted 30/30.
  - After P2-7. Review [8], [9.2] step 2.
- [x] **P2-14 Game: read the collision plane.** Game `1c6bd9f7` `PworldArchiveReader` reads the plane and adds `Obstacle` and
  `BlocksVision` to the tile flags, keeping the ground biome so blending still works. Movement, bullets,
  sight and spawning then treat those tiles as walls, and the client draws raised blocks.
  - Done when: an integration test loads an archive with obstacles and finds them blocking, and the pinned
    Elderglen archive loads as before.
  - Checked: both new integration cases passed, along with the original Elderglen pin. The full game
    solution built with zero errors and the fixed-outworld filter passed 14/14. The generator's archive
    mapped all 386 blockers, preserving every ground biome and landing.
  - After P2-12. Review [5.6] stage 1. Update `GameData/README.md`.
- [x] **P2-15 Game: play a world with obstacles and tune the rules.** `4443fb7` Pin an archive with obstacles in a
  local fixed-outworld manifest. The prototype shows that the approach is safe and cheap, not that its
  densities play well: about 15 obstacles per screen, on 1.41% of playable tiles.
  - Done when: spacing and coverage for the first catalogue are settled and written into the scatter rules.
  - Checked: local manifests and a replay log are in `artifacts/obstacle-pilot`. A loopback avatar flanked
    cover at both resolutions. All 935 and 5,524 road steps passed game collision, respectively. The rules
    retain the tested spacing and patch coverage at 1.97 and 5.11 obstacles per camera area.
  - After P2-11 and P2-14. Review [5.4], [11.2].

## Phase 3: Contract

What the two projects agree on: movement rules, sight limits, the archive format and shared code.

### Blocking water, rehearsed on Elderglen

- [x] **P3-1 Traversal table in the catalogue.** (`70706ed`) One table for both projects: deep ocean, ocean, lake and
  river block; shallow water, reef and stream slow; glacier is walkable and slow. In `TraversalMap`, shallow
  water, reef and glacier block today and become walkable. Sites and landings are not placed on glacier;
  roads may cross a frozen river. Define the optional archive entry that carries the table.
  - Done when: `TraversalMap` takes its rules from the table, with a test for each class.
  - Checked: 519/519 core tests, 15/15 canvas tests and 30/30 quick quality seeds passed. The full
    sweep accepted 100/100 islands, 100/100 continents and 97/100 archipelagos. Windows, Linux and
    published WebAssembly matched the golden fingerprint and the base, collision and traversal hashes.
  - After P2-3. Changes output. Review [4.3], [10.2]. Decisions 6, 8 and 11.
- [x] **P3-2 A `repack` command.** (`d89dbf0`) It adds or replaces one entry in an existing archive and copies every
  other entry byte for byte. Start the command-line tool of P7-1 with it.
  - Done when: a test repacks an archive and finds every untouched entry identical.
  - Checked: the addition and replacement test matched every untouched entry by SHA-256. The CLI built
    and repacked a generated archive. 520/520 core tests and 30/30 quick quality seeds passed.
  - After P1-16. Review [8], [10.2]. Decision 9.
- [x] **P3-3 Repackage Elderglen with the traversal table.** (game `a5895b68`) Start from the archive the game pins today, the
  one with the landmark pads. Add the table and change nothing else.
  - Done when: every existing entry is identical, and the new file's SHA-256 is noted here.
  - Checked: all 516 previous entry hashes match, including the manifest and the landmark pads.
    `metadata/traversal.json` is the sole addition. The current live pin still matches the source archive.
    The new `elderglen-expanse-traversal.pworld` SHA-256 is
    `853b44a877d351d2b5aaea1fc82734b9c12cc113d0d0f4338942d6412c47cd87`.
  - After P3-1 and P3-2. Review [6.5], [10.2]. Decision 9.
- [x] **P3-4 Crossing spacing in the quality report.** (`4ac8cdf`) Bank distance to the nearest bridge, ford or stream.
  - Done when: the report reproduces Elderglen's figures under the decided rule: median 15 units, 90th
    percentile 65, longest 146, and 28% of river tiles on a stretch with no crossing.
  - Checked: the original, landmark-pad and traversal archives each report 14.5, 65 and 145.5 units,
    with 15,889 of 56,641 river tiles (28.1%) on stretches without a crossing. The atlas built, the
    golden archive hashes matched, and 523/523 core, 15/15 canvas and 30/30 quick quality checks passed.
  - After P3-1. Review [10.1], [10.2].
- [x] **P3-5 Game: walk-only blocking.** (game `39a3d0f2`) Add a bullet-blocking bit separate from `Obstacle`, so a tile can
  stop walking without stopping bullets or sight and without being drawn as a wall. Tile flags have four free
  bits and wire enums are append-only, so this is additive. Put the walking test in `TileCollision`, which
  serves player movement, enemy movement, spawn placement, the clear-landing test and parcel preparation.
  - Done when: tests show a walk-only tile stops a player and an enemy, lets shots and sight through, and is
    not drawn as a wall.
  - Checked: the solution, including the Unity assemblies, built with zero errors. All 15 fixed-outworld
    integration tests passed. The new test exercised player and enemy motion in the same imported barrier,
    both ray channels, line of sight, and the wall geometry predicate after a client tile round-trip.
  - Review [5.6] stage 2, [10.2]. Decisions 6 and 9. Update `PROTOCOL.md` if the wire format changes.
- [x] **P3-6 Game: read the traversal table.** (game `87cf376f`) Deep water gets walk-only blocking from the table in the
  archive. A world without a table keeps today's rules, so fixtures and captures made against the archive
  pinned today stay valid.
  - Done when: the repackaged Elderglen blocks at rivers and lakes, and the archive pinned today behaves as
    before.
  - Checked: the game compared all tiles of the repackaged and pinned landmark-pad archives. The terrain,
    landings, and legacy flags and speeds outside the table matched. The two traversal integration tests
    passed, covering the real archive pair and rejection of malformed or unsupported tables.
  - After P3-3 and P3-5. Review [6.5], [10.2]. Update `GameData/README.md`.
- [x] **P3-7 Game: enemies and deep water.** (game `be934304`) Enemies follow the same water rule as players. An encounter
  marked `AllowWater` spawns only in shallows, reef and streams.
  - Done when: tests cover an enemy at a river bank and an `AllowWater` spawn.
  - Checked: an authored enemy crossed the legacy river and stopped at the same river bank with the
    traversal table. The live spawn director spawned packs in shallows, reef and streams and excluded
    deep water, dry ground, glacier and walking-blocked stream tiles. Both integration tests passed.
  - After P3-5. Review [10.2], [10.3].
- [x] **P3-8 Game: saved positions.** (game `f98d545d`) Choose and build the rule for a player whose saved position is in deep
  water or belongs to the old archive. `ServerWorld.PrepareResourceAdmissionAsync` admits a player only if
  the saved position matches the map fingerprint and is clear of collision.
  - Done when: tests admit both kinds of player at a valid position.
  - Checked: an authenticated local fixed-outworld repack preserves the original checkpoint identity after
    verifying every original archive entry. Both loopback logins passed. A clear checkpoint stayed at its
    saved position and a flooded checkpoint resumed at the registered landing with resources and timers
    preserved. Backend guard tests rejected moves outside the verified local landing and altered timers.
  - After P3-5. Review [10.2].
- [x] **P3-9 Game: pin the repackaged Elderglen.** (game `2acd7437`) Put the new hash in
  `GameData/Worlds/elderglen-expanse.json`, as was done for the landmark pads. Parcels are prepared again
  under the new hash. The 34,332 land tiles that touch blocking water stop counting as usable ground, so a
  parcel site or anchor can move.
  - Done when: the server starts on the new archive, and a comparison of parcel assignments and anchors is
    noted here.
  - Checked: local regional server startup and the portal round-trip passed on the new pin. All 20
    fixed-outworld integration tests passed. Both builds assigned all 4,194,304 tiles to 155 parcels.
    After one-to-one nearest-anchor matching, 3,218 tiles changed parcels and 14 anchors moved, by up to
    1.80 units. Row ordering renumbered 26 parcels, giving 431,515 differences by raw parcel id.
    The new geometry fingerprint is `21a5fe235d6019a72e02458be775cdf3e3187fd654c9d32e554b03b8d0747179`.
  - After P3-6, P3-7 and P3-8. Review [10.1], [10.2]. Decision 9.
- [x] **P3-10 Game: playtest the crossings.** (game `f58f74b7`) Elderglen has 33 bridges and 65 wadeable stream reaches. Judge
  whether rivers and lakes shape movement well, and measure how much longer journeys become; the review did
  not. Too few crossings means a ford or a bridge, which is a terrain change and one more pinned archive.
  - Done when: the verdict is noted here, with any follow-up as new tasks.
  - Checked: loopback movement kept the sampled bridge at 6.00 units and stream at 4.50. The river
    bend changed from 5.50 to 20.81 units (2.60 to 8.20 seconds of
    replay ticks), and the lake shore from 12.50 to 38.94 units (6.00 to 11.20 seconds).
    Ten sampled journeys and all 7,268 steps of the 14 published roads and approaches were checked
    with the game footprint. All published steps stayed walkable. Exactly 34,332 formerly clear
    non-water tile centres lost clearance.
  - Verdict: keep the current crossings. The bank detours change off-road routes, including one
    5.00-to-65.02-unit river detour, while the published approaches remain intact.
  - After P3-9. Review [9.2] step 3, [10.3], [11.2].

### Sight limits

- [x] **P3-11 Game: confirm the radius in play.** (game `797abd0b`) The review read the code and did not run the game. On
  Elderglen, terrain and enemies should appear only within 10 units, inside a view 42 units deep.
  - Done when: what happens is noted here. If Elderglen looks right, find what compensates before P3-12.
  - Checked: on clear Elderglen ground at tile (752, 264), a loopback client received terrain and the
    enemy at 10 units. Fresh ground and the enemy at 10.5 units stayed undisclosed. Walking half a unit
    brought the far enemy into view and dropped the first enemy outside the cap. Discovered terrain
    stayed cached, which explains why previously visited areas extend beyond the fresh 10-unit reveal
    inside the reference camera's configured 42-unit ground depth.
  - Review [3.4], [11.2].
- [x] **P3-12 Game: reveal and disclosure in world units.** (game `48246808`) Define both as 40 world units, converted per map
  and capped at 20 tiles, in `GameplayViewRules`, `ServerWorld.EnemyDisclosureDistance`, `PlayerFogState` and
  the `server.tileDiscoveryRadiusTiles` setting. Nothing changes on a map that exists today: a 2-unit map
  keeps 40 units and Elderglen keeps 10.
  - Done when: tests give 20 tiles at tile sizes 0.5, 1 and 2, and 10 tiles at 4.
  - Checked: the full game solution built with zero errors. Geometry tests gave 20, 20, 20 and 10 tiles,
    respectively. Loopback clients confirmed the 40-unit disclosure limit on a 4-unit map and the
    10-unit limit on Elderglen. Live actor-interest setting changes still passed their regression test.
  - After P3-11. Review [10.2]. Decisions 4 and 5. Update the backend README, which says "20 map tiles".
- [x] **P3-13 Game: the other tile-counted sizes.** (game `8baf6dec`) The actor interest radius (96 tiles by default), the
  parcel size (`TargetPlotArea`) and the spawn director's `CellSizeTiles` are counted in tiles too. Express
  them in world units and convert per map. That would change Elderglen's parcels and spawn cells, so choose
  for each whether Elderglen keeps today's value.
  - Done when: each is defined in world units, with a test at tile sizes 0.5 and 2.
  - Checked: tests at 0.5 and 2 units per tile passed for actor range, fixed and registry parcel areas,
    and spawn cells. Elderglen kept its 48-unit actor radius, 8-unit cells, and physical parcel budgets
    of 3,906.25 and 800 square units. Its prepared geometry fingerprint matched. The solution built
    cleanly, 22/22 fixed-outworld, 9/9 runtime-setting and 6/6 registry checks passed.
  - After P3-12. Review [3.4], [3.6] item 4.

### Schema version 2

- [x] **P3-14 Catalogues in the manifest.** (`256bab6`) Biomes, obstacle archetypes and region themes, each as a stable
  string id plus a numeric index for that archive. Readers map by id. The biome table moves into the
  catalogue to get its ids. Today the archive stores the C# enum ordinal and the game adds one, so inserting
  or appending a biome breaks the mapping.
  - Done when: a test reorders the biome enum and an archive still reads correctly by id.
  - Checked: a test rewrote all biome indices and verified full and streamed reading. A separate
    build swapped `DeepOcean` and `Grassland` enum values and verified a current archive and the
    original Elderglen. Golden hashes, 525/525 core, 15/15 canvas and 30/30 quick quality checks passed.
  - After P2-3. Review [6.4], [6.5], [7.2]. Decision 8.
- [x] **P3-15 Catalogue snapshot in the archive.** (`1346445`) Archetype ids, footprints, classes and tags, plus the
  traversal table, so the game never depends on generator code or enum order.
  - Done when: an archive can be interpreted with no catalogue files present.
  - Checked: an archive-only archetype retained its own footprint and tags through read and re-export.
    The reader rejected a replaced traversal table. Windows, Linux and published WebAssembly matched the snapshot digest,
    including the catalogue snapshot. 527/527 core, 15/15 canvas and 30/30 quick quality checks passed.
  - After P3-1 and P3-14. Review [5.6], [6.5]. Decision 8.
- [x] **P3-16 Named planar layers.** (`383fabe`) Layers as named planes with a declared type, resolution and encoding, so
  layers can differ in resolution and optional ones can be skipped. Store each value as the difference from
  its left neighbour. Slope and shore distance can be recomputed from elevation and need not be stored.
  - Done when: an Elderglen-sized archive is about 7.7 MB or less, down from 20.0 MB, with every field
    recoverable.
  - Checked: original Elderglen went from 20,047,424 to 7,524,239 bytes. The canonical terrain fingerprint and
    all four gameplay fields on 4,194,304 tiles matched. The lossless profile retains the exact slope and shore
    samples. Full and streamed readers round-tripped both reservation widths, and an optional lower-resolution
    plane was skipped. The core suite passed 529/529 before the extra wide-planar case, then archive tests passed 30/30.
  - Review [6.3], [6.5].
- [x] **P3-17 Options written field by field.** Every field is required. Today options are a serialized C#
  record, and a property missing from an old manifest takes the current default on read.
  - Done when: a version 2 manifest with a missing option fails to read.
  - Checked: removing each option in turn, including the nested physical size and gameplay fields or the entire
    options object, failed through the archive reader. All 31 archive tests passed.
  - Review [6.4], [6.5].
- [x] **P3-18 Version 2 writer and reader, with version 1 kept.** Version 2 keeps the guarantees of phase 1:
  deterministic bytes, a content hash verified on read, the fingerprint format recorded. The version 1 reader
  stays for as long as a version 1 archive is pinned. An archive is the source of truth: the game never
  regenerates a pinned world from a seed.
  - Done when: one reader loads the pinned Elderglen archive and a version 2 archive.
  - Checked: the same reader verified pinned schema 1 Elderglen and its 7,533,483-byte schema 2 conversion,
    including all 4,194,304 tiles. The schema 1 golden digests held. Native schema 2 ZIP bytes and digests
    matched on Windows and Linux, and CI now checks them. All 536 core tests passed.
    The live pin retains the schema 1 authored-pad extension.
  - After P3-14 to P3-17. Review [6.5].
- [x] **P3-19 Shared library.** A small `netstandard2.1` library that holds the reader, the data model and
  the enums, for the generator, the game server and Unity.
  - Done when: the generator uses it and its tests pass.
  - Checked: the generator now delegates ZIP validation and decoding to `ProceduralWorld.Archive`.
    The full solution built, all 536 core and 15 canvas tests passed, and native golden exports preserved
    the schema 1 digests and schema 2 ZIP bytes on Windows and Linux. The final archive checks passed 37/37.
  - After P3-18. Review [6.5].
- [x] **P3-20 Game: adopt the shared library and schema version 2.** (game `3c893bd7`) Replace the game's own manifest and
  gameplay DTOs, biome table and danger bands. Map biomes by id instead of ordinal plus one. The 11-byte
  record is hard-coded in the game's reader and validator; keep that path for version 1.
  - Done when: the game loads Elderglen through the version 1 path and a version 2 archive through the new
    one.
  - Checked: 23/23 fixed-outworld and 6/6 backend registry tests passed. Both game loaders read the schema 2
    fixture, and the registry rejected modified gameplay metadata. The live schema 1 Elderglen verified its
    original 155 prepared parcels. An isolated Unity dependency sync copied the shared assembly.
  - After P3-19. Review [6.4], [6.5]. Update `GameData/README.md`.

### Objects and art

- [x] **P3-21 Object records.** A sparse optional entry indexed by chunk: stable id, archetype index,
  position, rotation, variant.
  - Done when: records round-trip and agree with the collision plane.
  - Checked: full and streamed reads preserved object records and reconstructed every obstacle. A test
    changed collision and rebuilt both archive hashes; the reader rejected the mismatch. The golden
    world stores 129 records in ten sparse entries using 3,533 compressed bytes. Schema 1 digests held,
    schema 2 ZIP bytes matched Windows and Linux, and 537/537 core tests passed.
  - After P2-12 and P3-15. Review [5.6].
- [x] **P3-22 Game: art per archetype.** (game `7055241a`) Send object records for discovered chunks and map archetype id to a
  prop on the client, with a generic boulder for unknown ids. An unknown id must still block.
  - Done when: a known archetype shows its prop, an unknown one shows the boulder, and both block.
  - Checked: actual loopback clients received each prop once on footprint discovery, discarded prior
    generation state, and withheld props from the legacy peer. Both the known and foreign footprints blocked
    all three collision channels. The Unity client compiled and an isolated Unity render showed the two meshes
    side by side using their production artwork selection and transforms.
  - After P2-14 and P3-21. Review [5.6] stage 3. Update `PROTOCOL.md`.
- [x] **P3-23 Both: catalogue and art for the other biome groups.** (game `7f67b715`) [5.5] has a starting list for each.
  Solid archetypes work before their art exists, as raised blocks. Low, concealment and hazard archetypes
  wait for phase 6.
  - [x] Grassland, savanna, shrubland
  - [x] Marsh, stream, shallow water
  - [x] Desert, badlands
  - [x] Tundra, alpine meadow, rocky mountain
  - [x] Snow peak, glacier
  - [x] Ash waste, volcanic, blightlands
  - Done when: each ticked group has archetypes, scatter rules and client art, and its worlds pass P2-8.
  - Checked: layout 11 adds thirteen solid archetypes. Seed 1337 placed them across all sixteen listed
    biomes, including stream, shallow water and glacier. The independent obstacle validator passed on
    the 512 x 320 and 2048 x 1280 rasters. The 300-seed sweep accepted 297, with the same three pre-existing
    archipelago road-loop failures. Unity compiled and rendered all thirteen meshes. Core passed 538/538,
    canvas 15/15, the published atlas matched the native golden digests, and Windows and Linux emitted
    byte-identical schema 2 archives.
  - After P2-15 and P3-22. Changes output. Review [5.5].

## Track R: World registry

The game's world registry, which staged releases and land ownership use, cannot take a generated world today.
Every task here is in the game repository. The track can run beside phases 1 to 3, and phase 4 cannot finish
without it.

- [x] **R-1 Game: raise the registry reader's limits.** (game `d5ef46c7`) `WorldMapValidation.Read` stops at 262,144 tiles and
  32 MiB expanded. Raise it to what the fixed-outworld reader already allows: 2048 x 2048 tiles and 128 MiB.
  - Done when: the registry reader accepts a generated 2048 x 2048 world at 2 units per tile.
  - Checked: the registry imported the generated schema 2 continent in 2.00 seconds. It verified
    4,194,304 tiles, four landings and object data from an 8,538,681-byte archive that expands to
    89,325,946 bytes. The six backend registry tests passed, including oversized and malformed archive checks.
  - Review [10.1], [10.2]. Decision 13.
- [x] **R-2 Game: allow geometry version 3 in an epoch.** (game `67e638b8`) The registry's parcel rule (`RequireGeometry`,
  geometry version 1) needs every plot to be one connected piece, and it rejected all ten generated
  continents tried because rivers and inlets split the plots. The fixed-outworld preparation
  (`FixedOutworldGeometry.Build`, version 3) accepted every one. Today an epoch must name version 1.
  - Done when: an epoch that names version 3 validates for ten 512 x 512 continents and one 2048 x 2048
    world, all at 2 units per tile.
  - Checked: ten 512 x 512 continents (seeds 0–9) and the 2048 x 2048 continent built and validated
    geometry 3. Each tile was assigned, with 136–145 connected parcels on the small maps and 1,865
    on the large map at the original 1,125-tile target. Six registry and six fixed-outworld geometry tests passed.
    Game commit `f35a6f8d` advertises connected geometry separately from the legacy readiness field.
  - Review [10.1], [10.2]. Decision 13.
- [x] **R-3 Decide the parcel size.** On the decided world, a target of 977 tiles (Elderglen's parcel size in
  world units) gives about 2,090 parcels some 62 units across. The registry's default of 1125 tiles gives
  1,861. Its maximum of 4096 tiles gives 530, some 128 units across. Elderglen has 155. This is a question
  about the land economy more than about the map.
  - Done when: the target area is noted here.
  - Use **16,384 square world units**, or 4,096 tiles at two units per tile, for the target. Keep the
    registry minimum of 320 tiles (1,280 square units). On the generated continent, the three targets
    produced 2,088, 1,865 and 533 connected parcels. The selected target has a 128-unit nominal side,
    and all 533 parcels contain open land. This keeps the new world's parcel count within the existing
    registry budget while leaving several hundred parcels available for the land economy.
  - Review [10.1], [10.3].
- [x] **R-4 Game: plot limits for 2-unit tiles.** (game `cd1316fc`) Parcel preparation refuses more than 2,048 plots, and more
  than 150,000,000 plot-to-tile comparisons, which is 35 plots on a 2048 x 2048 map. An epoch's target plot
  area must be 64 to 4,096 tiles.
  - Done when: the limits admit the size from R-3 on a 2048 x 2048 map.
  - Checked: the selected settings produced 533 parcels in 0.61 seconds, down from 9.95 seconds on
    the same map. All eleven geometry hashes from R-2 and the selected-area hash matched. The registry packet
    accepted the last tile of the full-size raster and its highest supported parcel ID after negotiation.
    The registry, fixed-geometry, and packet tests passed.
  - After R-2 and R-3. Review [10.1], [10.2].
- [x] **R-5 Game: store parcel geometry as an artifact.** (game `e3e69cbd`) The registry stores geometry as JSON with one
  number per tile, and rebuilds it whenever a map is validated or a server loads it. Preparing about 2,000
  parcels took over two minutes. Store and verify a compact artifact, as the fixed-outworld path does.
  - Done when: a server starts on a 2048 x 2048 registry world without preparing its parcels again.
  - Checked: a fresh loopback game server loaded the prepared registry epoch and took its first tick in
    4.29 seconds. The geometry archive held 533 parcels and all 4,194,304 tile assignments in 163,543 bytes
    (15,122,404 bytes as JSON). The semantic geometry hash matched R-4. Registry and fixed-geometry tests
    passed, including rejection of damaged geometry and a mismatched raster size.
  - After R-2. Review [10.1], [10.2].
- [x] **R-6 Decide the companion world.** The registry cannot be switched on with fewer than two enabled
  worlds, and a host needs two to four available worlds in each context. The companion can be a second
  generated world or one that exists already. Elderglen's continent at the new scale and a new seed would
  make a pair.
  - Done when: the choice is noted here.
  - Use two generated continents in the first registry context, both 4096 units square at 2 units per tile.
    Compare the Elderglen continent seed (`-50501562`) alongside seed `1337` and other seeds in P4-6, and
    select the two final maps in P4-9. This keeps the existing half-unit Elderglen archive on its separate
    fixed-outworld path. Start the registry rehearsal with the two named candidate seeds.
  - Review [10.1], [10.3].
- [x] **R-7 Game: check memory with the registry's worlds loaded.** A world of this size holds 192 MiB of
  tiles at 47.9 bytes per tile, and the registry wants two to four worlds per context.
  - Done when: server memory with the planned worlds loaded is noted here, and any reduction needed is a new
    task.
  - Measured in a fresh Windows loopback server with both rehearsal candidates loaded and ticking:
    1,100.8 MiB private memory, 1,119.7 MiB working set and 461.0 MiB live managed heap after collection.
    The first tick took 7.85 seconds. This measures map and geometry startup for one two-world context.
    R-8 measures the registry host with its hub and a connected client as well.
  - After R-1. Review [3.3], [10.2].
- [x] **R-8 Game: rehearse a publication.** (game `36812413`) Publish a generated 2048 x 2048 world through the backend's
  registry on the dev stack and load it on a server. The review called the readers and the parcel preparation
  as library code. It ran no server, no backend and no publication.
  - Done when: a server hosts the published world and a client enters it.
  - Checked: the disposable Dapr/PostgreSQL dev stack validated, stored and activated release 1. The game
    host downloaded the 17,038,764-byte protected package and loaded both published maps. A signed-in
    TCP client entered each through its hub gate and received 512 parcel assignments in each. The complete
    rehearsal took 74.30 seconds, and the combined test process working set reached 1,973.9 MiB at the final
    checkpoint. The full-sized ambient population uses the existing bounded replenishing cell cache.
    The two archive hashes are `d9c1ea12ceefd59eea7dc76497451be74966f1ab4ae6c5cf153983801757e39f`
    and `262e2f1273796591b21960bdff9d6bcd5e3c7204fd6d3b08c07a1978c529e7fd`.
  - After R-1, R-4 and R-5. Review [11.2].

## Phase 4: The 4096-unit outworld

The world that decisions 1, 2, 10, 12 and 13 describe. Phase 5 changes generated terrain, so a world exported
here gets those features only as a new pinned archive or a new registry epoch.

- [x] **P4-1 Raise the region limit.** The profile allows at most 64 regions. The decided density needs
  about 100.
  - Done when: a world with 100 regions generates and validates.
  - Checked: seed 1337 at 4096 x 4096 units generated exactly 100 regions and 220 sites in its
    count-based profile. Schema 2 export and integrity verification also passed (11.41 seconds total).
  - Review [3.7], [10.1]. Decision 10.
- [x] **P4-2 Content budgets as densities.** (`dfc23ea`) `RegionCount`, `SitesPerRegion`, the three landmarks and the
  four to eight landings are counts, so content does not grow with the world: 26 to 28 sites and 12 regions
  at every size. Express them per unit of area or per region size, with an average of about one site per
  10 screens. A screen is 74.7 x 42 units.
  - Done when: a 4096-unit world has about 215 sites in about 100 regions.
  - Checked: density layout 12 generated 100 regions, 219 sites, five landmarks and six landings at
    4096 units on seed 1337. The site budget uses playable surface and rounds across all regions. The other
    budgets use map area. The schema 2 export passed integrity verification. All 540 core tests, 15 canvas
    tests and 30 quick-sweep worlds passed.
  - After P4-1. Changes output. Review [3.7], [10.1]. Decision 10.
- [x] **P4-3 A density weight per region.** (`277da46`) Busy regions are as dense as Elderglen, at one site per
  5 screens, with quiet wilderness between them. The weights are tuning, set when candidate worlds are
  compared.
  - Done when: site density differs between regions by a recorded weight, and the world average holds.
  - Checked: weighted layout 13 at variation 0.85 produced 215 sites in 100 regions. Recorded weights
    ranged from 0.143 to 1.993 and averaged 1.000 by area. The quietest and busiest quartiles held
    11.6 and 44.9 sites per million square units, respectively. Schema 2 verification passed.
  - After P4-2. Changes output. Review [10.2], [10.3]. Decision 10.
- [x] **P4-4 Stable site and landmark ids.** (`e90ef34`) Ids are positional today, `(region - 1) * 6 + slot + 1`. They
  must be stable before the game stores anything against them.
  - Done when: adding or removing one site leaves every other id unchanged.
  - Checked: reserving one placed site removed it and preserved every other site's ID. Density layout 14
    keys sites and landmarks by tile coordinate. The 4096-unit schema 2 archive verified with unique site,
    landmark and encounter IDs. All 61 targeted planner and profile tests passed.
  - Review [7.3].
- [x] **P4-5 Recipe files.** (`21686e0`) One file holds everything that defines a world: options, profile, layout
  archetype, catalogue versions, override layer. It is the unit to review, version and regenerate from.
  - Done when: a world generated from a recipe file equals the same world generated from code, and
    Elderglen's recipe exists as a file.
  - Checked: the 4096-unit candidate produced byte-identical archives from the file and from its code
    options, with SHA-256 `B3BE0E91A2F10FC8410D138EF00F8F43661C141BBE2ED27D87AB805FBF8C13E2`.
    The historical Elderglen recipe records the original archive, exact generator revision and layout 6.
    That revision reproduced its terrain fingerprint `525BC044E84526D508E7E6CCCEE239C72C5D153A329350D844EFF5553DD91D7B`.
  - Export a current recipe with `dotnet run --project src/ProceduralWorld.Tool -c Release -- export world.pworld --recipe recipes/elderglen-continent-4096.json --schema 2`.
  - After P1-4. Review [8].
- [x] **P4-6 Curator.** (`bfae76a`) Generate many seeds for a recipe, score each on measurable properties (biome
  coverage, route length, chokepoint count, cover density by tier, landing balance, crossing spacing) and
  write a contact sheet of thumbnails with scores. It must be able to choose more than one world, because the
  registry needs two.
  - Done when: a sweep writes a ranked contact sheet, with Elderglen's recipe scored among the candidates.
  - Checked: nine 4096-unit candidates generated and scored. The contact sheet rendered all nine previews
    in Edge. Seeds 5 and 1 led at 70.92 and 70.26. Elderglen's seed scored 68.26 and placed fourth.
    The JSON ranking records biome shares, route lengths, chokepoints, cover by danger tier, landing
    balance and crossing spacing. Run with `--curate recipes/elderglen-continent-4096.json <output directory>`.
  - After P3-4 and P4-5. Review [8], [10.2]. Decisions 12 and 13.
- [x] **P4-7 Check acceptance at the decided scale.** (`e05ed39`) Repeat the first table in [10.1]: continents from seeds
  0 to 19 at 1024, 2048 and 4096 units, all at 2 units per tile. Try islands and archipelagos too; all four
  tried at 4096 units were rejected.
  - Done when: 4096 units is accepted as often as the smaller sizes, which are 20 of 20 today, and the island
    and archipelago results are noted here.
  - Checked: continents accepted 20/20 at all three extents. The 4096-unit continents had 100 regions
    and a median of 214 sites. The 4096-unit islands accepted 4/4. Archipelagos accepted 3/4, with
    seed 0 unable to fit a complete regional road loop. Median measurements over the accepted continents
    at 2 units per tile are below. Reproduce with `dotnet run --project tools/pw-probe/Probe -c Release -- densityquality`.

  | Extent | Playable screens | Main route | Slowest landing at 6 units/s | Sites | Screens per site | East-west river run |
  | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
  | 1024 | 144 | 572 units | 74 s | 13 | 11.1 | 8 units |
  | 2048 | 592 | 1090 units | 136 s | 53 | 11.2 | 8 units |
  | 4096 | 2413 | 2135 units | 271 s | 214 | 11.3 | 8 units |

  - After P1-13 and P4-3. Review [10.1], [11.2].
- [x] **P4-8 Epoch draft export.** (`dfe060c`, game `e009d15b`) Export with each world the landings and the boss sites that meet the
  registry's placement rule: 1 to 32 landings on safe ground, and 1 to 16 required bosses on ground of high
  danger or above with clear tiles around them. An operator then starts from the generator's records.
  - Done when: the draft for a generated world passes the registry's landing and boss placement checks in the
    game.
  - Checked: `--epoch-draft <file>` wrote a draft bound to the exact 4096-unit Elderglen candidate
    archive. The game verified all six landings, three reachable bosses with clear dodge areas, and both
    reviewed spawn profiles. The six backend registry tests also passed with the upgraded archive reader.
  - After P4-4. Review [10.1], [10.2]. Decision 13.
- [x] **P4-9 Choose and export the worlds.** (`0f047e7`) Compare the candidates, Elderglen's continent among them. Export
  the chosen outworld, and a companion if R-6 calls for a generated one, at 4096 units and 2 units per tile,
  with obstacles, the traversal table and an epoch draft.
  - Done when: each chosen world has a recipe file, an archive and a hash noted here.
  - Selected Windward Reach (seed 5) and Ironwater Coast (seed 1), the two highest scores of the nine
    candidates. Windward Reach's 2,312-unit main approach is closest to the playtest target. Ironwater
    Coast has the more balanced landing routes. Each export has 100 regions, a traversal table, objects,
    six safe landings and three registry-validated bosses. Recipes are in `recipes/` and the verified
    exports and epoch drafts are in `artifacts/phase4/selected/`.
  - Windward Reach archive SHA-256 `82593AA078967A80E0625E4850FB69A0E9915879FEAE30F4B707C837E3E7E01D`.
  - Ironwater Coast archive SHA-256 `4E5F5F3EC39C660AF5122114017B2A8BE07F803F56AFEF1E3EED14785248E35E`.
  - After phases 1 to 3, R-6, P4-6, P4-7 and P4-8. Review [9.2] step 4. Decisions 1, 2 and 12.
- [x] **P4-10 Game: outworld detection.** (game `03e21c3c`) The client enables outworld ground materials only when the map is
  exactly 2048 x 2048 tiles with a tile of 0.5 (`TileWorldRenderer.OnMapInfoReceived`). Make it hold for an
  outworld of any size and tile.
  - Done when: a 2048 x 2048 map at 2 units per tile gets the outworld ground materials, and Elderglen still
    does.
  - Checked: the actual Unity tile renderer, with the game's texture pack, enabled outworld materials
    for the 2-unit map and the original half-unit Elderglen packet. It disabled the pack for an ordinary
    map. Six game integration tests passed, including legacy packet and live negotiation checks.
  - Review [3.4], [10.2].
- [x] **P4-11 Game: run the new world as a fixed outworld.** (game `3bbbac0b`) Add a fixed-outworld manifest for local testing,
  with the parcel area from R-3.
  - Done when: the server starts on it with `--fixed-outworld` and `--local-prototype`.
  - Checked: the game CLI started on loopback with both flags, registered Windward Reach on the
    NonLadder hub's northern terrace and loaded 534 prepared parcels. The fixed prototype uses the
    R-3 area terms and pins its geometry at `002a607cec5f90ac435073ba8fef2dba4f558f907dc5f7a2f3709f878dc6d064`.
  - After P4-9, P4-10 and R-3. Review [10.2].
- [x] **P4-12 Game: playtest it.** Look at tile scale on screen (30 to 37 by 21 tiles), cover, crossings,
  site density and travel time: 3.9 to 9.8 minutes from a landing to the endgame at 10 to 4 units per second.
  If 2-unit cover and coastlines are too coarse, 1-unit tiles are the fallback.
  - Done when: the verdict is noted here, with any follow-up as new tasks.
  - Keep 2-unit tiles. Game-camera captures covered approximately 37 by 21 tiles. The shore blended
    cleanly across shallow water, sand and land. The bridge and nearby cover were distinct at that scale.
    The game collision solver crossed the 42-unit sampled bridge, stopped at the adjacent bare river,
    and cleared all 998 segments of the main route.
  - The 2,312-unit approach takes 3.85 to 9.64 minutes at flat speeds of 10 to 4 units/s. With published
    terrain speed multipliers, the same route takes 3.53 to 8.83 minutes. Windward Reach has 203 sites,
    about one per 12 playable screens. The signed-in client walked 161 units in 35.93 seconds, confirming
    179 of 180 poses and receiving 4,493 terrain tiles, 4,492 parcel assignments and 11 props.
    Unity captures are in `artifacts/phase4/playtest/`.
  - After P4-11. Review [3.6] item 3, [3.7].
- [x] **P4-13 Game: release through the registry.** (game `0b30e7bc`) Publish the world and its companion with epoch terms:
  landings, required bosses, spawn and castle profiles.
  - Done when: both worlds are enabled in the registry and land can be owned on the new one.
  - The disposable USEast NonLadder registry activated both named worlds in release 1. A signed-in
    client entered Ironwater Coast (518 parcels) and Windward Reach (534 parcels) from the hub.
    Three paid misses preceded a reserved guardian challenge. The game test applied a fixture hit during
    the live guardian fight, returned the player to the hub and verified persisted ownership of parcel 43
    in Windward Reach epoch `e3c86c75e0b34ab8a056f319afda3d65`.
    The protected package and publication are in `artifacts/phase4/registry-release-4/`.
  - After P4-12 and R-8. Review [10.2]. Decision 13.

## Phase 5: Structure

Structure at the scale a fight happens at. Today a seed changes the outline of a world and not its layout.

- [x] **P5-1 Cliffs and terraces.** (`ebce12e`) In highland and badland biomes, quantize elevation into steps and mark
  the step edges as blocking where slope per world unit exceeds a threshold. Slope is computed and stored
  today and never consulted, so mountains and snow peaks are open ground.
  - Done when: a generated mountain range has blocking edges in the atlas traversal view.
  - After P3-1. Changes output. Review [4.3] change 2.
  - Seed 5 at 2 units per tile produced 1,702 blocked cliff edges with the standard obstacle catalogue.
    The traversal atlas displays the edges and schema 2 export preserves every classification.
- [x] **P5-2 Guaranteed passes.** (`6249e3d`) Open passes through cliff lines with the trial-and-rollback pattern the
  bridge planner already uses.
  - Done when: with cliffs on, nothing playable is cut off and the quality sweep accepts as many worlds as
    before.
  - After P5-1. Changes output. Review [4.3] change 2.
  - The 300-seed sweep with `--cliff-passes` matched the baseline at 100/100 islands, 100/100 continents
    and 97/100 archipelagos. The same three archipelago seeds failed the circuit check. A split-wall test
    confirmed that a pass joins both sides at route clearance and keeps the remaining cliff edges blocked.
- [x] **P5-3 Danger sources.** (`91b8461`) `BuildDanger` is centre proximity raised to a power, plus noise and altitude.
  Replace the centre with a small set of danger sources: points or polylines with falloff. One source at the
  centre is today's radial layout.
  - Done when: a world with two sources generates with two high-danger areas.
  - Changes output. Review [4.4].
  - Seed 5 produced two land areas above 0.8 danger with a separating sample below 0.65. The schema 2
    archive round-tripped the point and polyline. A sole centered radial source reproduced the original terrain.
- [x] **P5-4 Roads without a single centre.** (`1a8aaeb`) `DestinationScore` and `RoadNetworkPlanner.Polar` both assume
  one centre. Connect landings to the nearest source through junctions.
  - Done when: a two-source world passes route and clearance validation.
  - After P5-3. Changes output. Review [4.4].
  - A two-source continent sent its four landings through junctions to their nearest source. Both
    destinations received approaches, every road step cleared the required radius, and the archive
    retained both destination nodes. The quick sweep accepted all 30 legacy worlds.
- [x] **P5-5 Layout archetypes.** (`560d8ad`, `30673a0`, `578e6d5`, `7006d75`, `f659d73`) One at a time, each selectable in a recipe:
  - [x] Twin peaks (`560d8ad`). The 100-seed recipe sweep passed all worlds. Seed 5 reached elevation
    0.950 and 0.944 near the two sources, with a local median of 0.719 between them. Schema 2 verified.
  - [x] Spine range with passes (`30673a0`, needs P5-2). The 100-seed recipe sweep passed all worlds.
    Seed 5 retained 500 blocked cliff edges and passed route and arena clearance after export.
  - [x] Caldera with an island endgame (`578e6d5`). All 100 worlds passed. Every endgame court was within
    31 world units of the island centre. The exported test world retained the lake and both cleared routes.
  - [x] Island chain with one tier per island (`7006d75`). All 100 worlds passed. The exported test
    seed had two navigable channels and median unreserved danger of 0.212, 0.380 and 0.749 from west
    to east. Its endgame court was on the eastern island.
  - [x] Frontier with a one-sided gradient (`f659d73`). 98/100 passed the 95% sweep threshold. Seeds 12
    and 83 could not place independent arena approaches. The exported test seed's unreserved west,
    middle and east bands had median danger 0.086, 0.420 and 0.749.
  - Done when: each ticked archetype passes the quality sweep.
  - After P5-4. Changes output. Review [4.4].
- [x] **P5-6 Region themes as data.** (`07e3300`) Themes are four hard-coded values chosen by majority vote, and
  Elderglen shows three of them. Move them to the catalogue, allow more than four, and give regions names and
  modifiers. With about 100 regions, four themes would repeat about 25 times each.
  - Done when: themes load from the catalogue and a world uses more than four.
  - After P2-3. Changes output. Review [4.5], [7.2].
  - The 4096-unit Elderglen candidate had 100 distinct region names and used all ten catalogue themes.
    The schema 2 archive preserved the theme identifiers and site-density and encounter-budget modifiers.
- [x] **P5-7 Regions that follow the land.** (`7129ed6`) `RegionPlanner` picks farthest-point seeds and grows them by
  breadth-first search, so borders ignore rivers, ridges, biomes and danger. Grow with a cost that makes
  rivers, cliffs and biome changes expensive. Seed regions per danger band, so a region means a difficulty.
  - Done when: a measured share of border length lies on rivers, cliffs or biome changes, and regions' mean
    danger spans the bands. Today eleven of Elderglen's twelve regions sit between 0.17 and 0.37.
  - After P5-1. Changes output. Review [4.5].
  - On the same 4096-unit candidate with cliffs enabled, the share of internal border edges on a biome
    boundary or within one tile of a river or cliff rose from 4.93% (1,044/21,178) to 10.07%
    (2,159/21,435). Mean region danger covered Safe through Severe, ranging from 0.078 to 0.841,
    with seven Severe regions. The recipe and schema 2 archive verified.
- [x] **P5-8 Site and landmark templates as data.** (`8ca7176`, `11340f2`) Twelve site recipes and three landmark patterns are
  `switch` statements that paint floor tiles (`WorldSite.cs`, `SiteTemplate.cs`, `LandmarkTemplate.cs`). Make
  them tile templates in the catalogue, with obstacle cells, entrances and spawn sockets, rotated and
  mirrored on placement. Move encounter families to data too.
  - Done when: today's recipes come from files, and one template has walls.
  - After P2-10. Changes output. Review [4.6], [7.2].
  - [x] Move the existing recipes, floor patterns and encounter families into the catalogue (`8ca7176`).
    41 focused checks passed and the Windward Reach export matched the pinned archive byte for byte.
  - [x] Stamp authored tile patterns with transforms, entrances, spawn sockets and walls (`11340f2`).
    The Twin Peaks export had six stamped sites, twelve walls and five combinations of rotation and
    mirroring. All six site encounters used sockets and entrances from the exported templates.
- [x] **P5-9 Arena cover templates.** (`4f69ede`) A court with an authored cover pattern (ring of pillars, cross walls,
  offset blocks) that the encounter's bullet patterns are designed against, with spawn sockets in place of
  the fixed three-by-three lattice. Arena cover comes from templates, not from scatter.
  - Done when: an encounter site is built from an arena template and passes P2-8.
  - After P5-8. Changes output. Review [4.6], [5.3].
  - The `offset-walls` court passed the P2-8 traversal and obstacle checks. Its schema 2 export retained
    two solid walls, all three authored spawn sockets, six clear entrances and the Rotating Arcs pattern.
    Measured centre clearance with cover was 9 world units.
- [x] **P5-10 Game: a consumer for sites and encounters.** The game reads none of the generator's sites,
  encounters or regions. It builds its own spawn cells, and its landmark and site stamping is commented out.
  Cover reaches the game through the collision plane; spawn sockets and arena encounters need a deliberate
  hand-off.
  - Done when: the hand-off is designed and its tasks are added here.
  - After P5-9. Review [2], [4.6].
  - `PworldArchiveReader.ReadPlanar` already reads the shared gameplay metadata for entry and landing
    positions. It can build an immutable activity index for each `TileWorld` from the existing region
    labels, site records, encounter records and template placements. Resolve tile positions to world
    coordinates using the manifest's tile size and the same tile-centre convention as archive props.
    Validate references, playable sockets, entrance clearance and encounter definitions on world load.
  - `SpawnDirector` can leave ordinary spawn cells active outside encounter footprints and use the
    authored sockets inside. Game content maps the archive family and pattern to an approved enemy
    roster and attack definition. The server owns activation, active enemy count, completion and reset.
    Identify an encounter by the loaded map instance and the archived encounter ID, and use the pinned
    epoch's gameplay content. Old maps without activities keep using their existing spawn cells.
  - Walls already use object chunks and the collision plane. Send discovered sites and arena cues on
    the same map scope as archive props. Use the exported Twin Peaks court with two walls, three
    sockets and Rotating Arcs as the hand-off fixture. Implementation and acceptance checks are in
    B-17 through B-19.

## Phase 6: Scale and semantics

Cheaper generation for large worlds, and tiles that do more than block or slow.

- [x] **P6-1 Coarse simulation grid.** (`987363b`) Run climate, hydrology and layout on a fixed physical grid of 4 to
  8 units per cell, and derive gameplay tiles from it. A 4096-unit world is then 512 to 1024 cells a side for
  the expensive passes, whatever the tile size.
  - Done when: the time of those passes depends on world size and not on tile size.
  - Changes output. Review [3.5], [7.4].
  - `UseCoarseSimulation` derives the gameplay raster from four-unit cells. On the 4096-unit Windward
    candidate, both tile sizes shared a 1024 × 1024 simulation, 100 regions, 206 sites, 3,074 props,
    41 headwaters and the same 2,310.8-unit main route. For 2- and 1-unit gameplay tiles respectively,
    hydrology took 510 and 502 ms, region growth 276 and 275 ms, and final projection 535 and 3,125 ms.
    Schema 2 round-trips passed for the 2-unit Windward and terraced Spine Range fixtures.
- [x] **P6-2 Both: low obstacles.** (generator `261a9dd`, game `3a8b4c3e`) Stumps, logs, fences, pits and rubble block walking and let bullets and
  sight through. The generator sets only the walking bit in the collision plane, and the game maps it to the
  walk-only blocking of P3-5.
  - Done when: a low archetype stops a player in the game and lets shots pass.
  - After P3-5 and P3-22. Changes output. Review [5.2], [5.6] stage 2.
  - A fresh Windward candidate exported 4,078 walking-only props from all five archetypes. Both game
    loaders imported the generated stump at tile (334, 334). The player body stopped after 2.65 units
    while sight and the game projectile ray passed across the full 8-unit segment.
- [x] **P6-3 Both: concealment.** (generator `622bf7c`, game `fa59625b`) Tall grass, canopy and mist block sight only. The client draws a
  vision-only tile as a wall today; stop that.
  - Done when: a concealment tile hides what is behind it and can be walked and shot through.
  - After P3-22. Changes output. Review [5.2], [5.6] stage 4.
  - The Windward fixture exported 2,224 sight-only props across all three archetypes. Both game
    loaders hid the tile beyond the tall grass while movement and the projectile ray traveled all
    eight units. Unity rendered grass and mist on blended ground using the server's imported tile
    and prop records. The solid-wall control still raised wall geometry.
- [x] **P6-4 Game: a tile-effect model.** (game `c64ddf80`) Every walkable tile differs only by speed today. Choose a model
  that can carry lava that damages, ice that slides, mud that slows and vents that erupt on a timer.
  - Done when: one hazard works in play.
  - Review [4.8], [5.6] stage 5.
  - A sparse tile-to-effect index holds named effects independently of biome and collision. Damage
    effects run on server time after accepted movement. The existing speed channel can carry mud,
    while the same index can supply a retained-velocity rule for ice and a timed activation rule for vents.
  - A signed-in test client walked onto lava and saw health drop from 100 to 88 after the first pulse.
    Leaving the tile stopped damage, and sustained exposure caused death. Backend tests verified the
    terrain source survives durable death finalization and rejected mixed terrain/projectile evidence.
- [x] **P6-5 Hazard archetypes.** Hazards as a collision class in the catalogue, placed by scatter rules and
  written to the archive.
  - Done when: a generated hazard patch has its effect in the game.
  - After P6-4. Changes output. Review [4.8], [5.2].
  - Results: an opt-in Windward export included 393 walkable lava patches. Both game loaders resolved
    the same archived footprint to lava. A signed-in player walking onto it fell from 100 to 88 health
    on the first pulse. Leaving cleared exposure, and sustained contact caused an authoritative death.
    The full generator suite passed 555/555. Game implementation: `dc9a2444`.

## Phase 7: Tooling

World management. `repack` (P3-2), recipe files (P4-5) and the curator (P4-6) are above, because earlier
phases need them.

- [x] **P7-1 Command-line tool.** Add `generate`, `export`, `validate`, `inspect`, `render` and `sweep`
  beside `repack`, in a project of its own. The benchmark project is also the export tool today.
  - Done when: `--export` is gone from the benchmark and the tool does what it did.
  - After P3-2. Review [7.6], [8].
  - Results: the tool reproduced the pinned Windward archive byte for byte, produced the six-landing
    epoch draft, verified and rendered the archive, and accepted 30/30 seeds in the quick sweep.
    The benchmark rejected the former export option and completed its two-seed quick run.
- [x] **P7-2 Game: stop finding the generator by absolute path.** `WorldLoader` previously searched
  `C:\Users\spagu\dev\DevRPG\procedural-game-world\artifacts` and shells out to `dotnet run` on the benchmark
  project to export a seed.
  - Done when: the game holds no absolute path to this repository and does not call the benchmark.
  - After P7-1. Review [6.4], [8].
  - Results: seed lookup loads prebuilt files from game-relative directories or
    `BULLETHELL_WORLD_DIRECTORY`. The game integration runner passed default, named, short-flag and
    environment lookups from a temporary working directory using its bundled seed 1337 fixture.
    Game implementation: `072c0b52`.
- [x] **P7-3 World diff.** Compare two archives tile by tile and record by record, and render a heat map. The
  game pins every world by hash, so any change means a new archive; this shows what the new one changes.
  - Done when: `diff` between Elderglen's pinned archive and the repackaged one of P3-3 reports one added
    entry and no tile change.
  - After P7-1. Review [8].
  - Results: the original pinned Elderglen and its traversal repack had zero changed tiles, gameplay
    records or objects. The sole added ZIP entry was `metadata/traversal.json`. A second diff with
    different seeds and dimensions reported 4,096 changed tiles and 1,024 added tiles and rendered both.
- [x] **P7-4 Override layer.** A small authored file applied by its own pass: place or remove an obstacle,
  pin a site, paint a biome patch, mark a no-build zone. It is validated like generated content.
  - Done when: an override that cuts off land is rejected by P2-8.
  - After P2-8 and P4-5. Review [8].
  - Results: a pinned JSON sidecar now drives the timed override pass. Focused tests covered all five
    edit types and restored walkability and region membership after object removal. A Windward biome
    override was rejected by P2-8 at tile (958, 195). A valid override round-tripped with exactly six
    changed gameplay cells and no terrain changes.
- [x] **P7-5 Both: landmark pads as overrides.** The pads were a zip entry added by hand, and the game
  repository stores the 20 MB world twice because the second copy adds that 166-byte entry. Make the pads
  ordinary authored placements, kept in an override file beside one base archive.
  - Done when: the game repository holds one copy of each world.
  - After P7-4. Review [5.6], [6.3].
  - Results: the game manifest now pins one untouched Elderglen base, three authored obstacle
    placements and the traversal table. Comparing both composed versions with their previous pins
    matched all 4,194,304 tiles, four spawns and the checkpoint map fingerprints. Traversal, crossing,
    visibility, baseline geometry and signed-in checkpoint tests passed. Two older derived archives
    and two identical copies in tracked validation directories were removed. Game commits
    `813dc5fe` and `7376b1b7` also distinguish the sidecars from discoverable manifests.
- [x] **P7-6 World index.** An index of built worlds with recipe, fingerprint, content hash, quality report
  and thumbnail.
  - Done when: exporting a world adds or updates its entry.
  - After P4-5. Review [8].
  - Results: each verified CLI export updates the index beside it or at `--index`. A Windward export
    retained its pinned archive SHA, six-landing quality report and recipe. Three concurrent exports
    populated a shared index, and replacing one output updated its entry without adding a duplicate.
- [x] **P7-7 Atlas tools.**
  - [x] The game's camera rectangle and player body drawn at the cursor, at true scale
  - [x] Recipe import and export (needs P4-5)
  - [x] A shareable link that encodes the options
  - [x] Two worlds side by side
  - Done when: each ticked tool works in the published atlas.
  - Review [3.6] item 7, [8].
  - Results: Edge loaded the locally hosted Release AOT build. At four pixels per two-unit tile the
    overlay had an 84-pixel camera depth and a 1.4-pixel player diameter. An imported recipe kept its
    seed and climate offset through download and reopening its share URL. A pinned seed 1337
    overview remained next to the interactive seed 991 world. Canvas tests passed 15/15.
- [x] **P7-8 World phases.** One recipe plus a phase number gives variants of the same world: seasons, or the
  blight spreading outward one phase at a time. Each phase is its own pinned archive, which matches the
  registry's one frozen map per epoch.
  - Done when: two phases of one recipe share their landmass and differ only where the phase says.
  - After P2-1 and P4-5. Review [8].
  - Results: phases 3 and 4 of Windward produced distinct verified schema 2 archives. The game
    registry reader matched all 4,194,304 wet/dry, elevation, danger and walking samples, tile flags
    and original landings. The diff found exactly 242,684 new blight tiles and zero gameplay plane,
    object or record changes. The focused test constrained edits to the new radius band.

## Backlog

In the review, outside its suggested order. An item gets a "Done when" line when it is scheduled.

- [x] **B-1 Road cost and smoothing.** `RoutePlanner` used eight-direction A* whose cost was step length, danger
  and a river penalty, so roads are long straight runs at multiples of 45 degrees. Add slope and biome cost,
  and smooth the result. Changes output. Review [4.7].
  - Done when: a route avoids a steep or costly patch when it has a flat alternative, and smoothing
    keeps legal steps, constraints and crossings.
  - Results: `terrainAwareRoads` adds physical grade and biome costs followed by bounded raster
    smoothing. Six focused tests passed. A full Windward export retained six landings and five units
    of minimum route clearance. The original Windward recipe reproduced its pinned archive bytes.
- [x] **B-2 Road hierarchy.** Causeway, track and hidden path, instead of one width and surface for every
  road. Changes output. Review [4.7].
  - Done when: a reviewed export records all three classes and paints their distinct widths and surfaces.
  - Results: `useRoadHierarchy` exported Windward's 18 network roads as nine-unit causeways, six-unit
    tracks and 3.9-unit hidden paths. The decoded tracks used gravel, and hidden paths kept their
    original biomes outside road intersections and bridges.
- [x] **B-3 Fords and waterfalls.** Let streams form fords, so not every crossing is a stone bridge. Add
  waterfalls where a river crosses a cliff step. After P5-1. Changes output. Review [4.7].
  - Done when: one reviewed archive contains both ford and bridge crossings and downhill waterfall records.
  - Results: terraced Windward archived seven walkable stream fords, six bridges and two waterfalls
    with drops of 3.10 and 2.92 world units. The atlas Hydrology view marks each crest.
- [x] **B-4 Biome provinces and enclaves.** Give each region a climate offset so neighbours contrast, and
  allow enclaves: an oasis in desert, a glade in forest, hot springs in tundra. Changes output. Review [4.2]
  fix 3.
  - Done when: a reviewed map archives distinct adjacent province climates and connected examples
    of an oasis, a glade and a hot spring.
  - Results: opt-in Windward assigned climates to all 100 regions and archived 22 oases, 71 glades
    and 30 hot springs. The smallest enclave covered 102 tiles. The override runs before scatter,
    and preserves traversability, cliff classes, water and the road reservations.
- [x] **B-5 Signature biomes.** Salt flats, crystal fields, petrified forest and mushroom groves, each with
  its own obstacles and hazards. After P3-14. Changes output. Review [4.2] fix 4.
  - Done when: one archive contains all four biomes and both game loaders resolve their distinct
    solid objects and damaging, walkable hazard footprints.
  - Results: Windward exported 79,863 signature-biome tiles, 628 solid props and 364 hazard patches.
    Both loaders resolved every hazard tile to the expected effect with zero blocked footprint tiles.
    The generator suite passed 567/567 before the additional overlap regression, which passed
    separately. The fixed-outworld game suite passed 23/23. Game implementation `d7340de0`.
- [x] **B-6 Names.** For regions, rivers and peaks. Review [9.1].
  - Done when: the same recipe yields unique names for all three feature types on both exports.
  - Results: `--name-geography` named 12 regions, 41 rivers and four peaks in Spine Range.
    Two exports matched byte for byte. The atlas can focus any named headwater or summit.
- [x] **B-7 Dungeon and cave mode.** Rooms and corridors, or cellular caves, built with the same traversal,
  obstacle, encounter and archive code. The game server can call it in-process for fresh instances. After
  P2-1. Review [8].
  - Results: seed 2026 produced verified 128 × 96 room and cave archives at a two-unit tile size.
    A second room archive was byte-identical. The in-process server test loaded both modes and
    confirmed walkable entrances and walls that block walking, bullets and sight. Game change
    `a9f22574` exposes the mode through `--dungeon-layout rooms|cave`.
- [x] **B-8 Both: parcels from the generator.** Export land parcels that follow roads, rivers and region
  borders; they are connected by construction. This follows R-2 and needs a registry that accepts supplied
  parcels. Review [8], [10.2]. Decision 13.
  - Results: `--parcels 4096x320` grew parcels with higher costs across road, water and region
    boundaries. Windward exported 1024 connected parcels across all 4,194,304 tiles, with a
    minimum of 1318 tiles. Registry validation accepted six landings and three bosses, and
    the compact geometry preserved every supplied tile assignment. The integration test
    rejected different area terms. Game change `e4c4964f`.
- [x] **B-9 Instrument gameplay construction.** It takes 4.5 s of the 8.9 s at 2048 x 2048 and was not
  profiled. One route search costs 194 ms, and the road planner issues dozens. Review [7.4].
  - Results: `--timings` profiled the 2048 × 2048 Windward recipe. Construction took 2.64 s,
    of which 2.34 s was road network planning. Six regional arc searches took 1.40 s, six
    interior approaches took 0.62 s, and six coastal approaches took 0.15 s. The profiled
    export matched the pinned archive byte for byte.
- [x] **B-10 Cost fields for roads.** Compute one cost field outward from the core and one from each
  junction, and read every approach off those, instead of one search per candidate. Or plan roads on a
  coarser navigation grid and refine the chosen corridor. After B-9. Review [7.4].
  - Results: `useCoarseRoadSearch` plans on six-tile cells before running the shared fine search
    inside the corridor. If refinement fails, the full fine search can still find a legal route.
    Windward's network planning took 0.47 s, down from 2.34 s in the instrumented baseline.
    The archive verified with six landings and 18 regional roads.
- [x] **B-11 Bucket queue in the watershed pass.** Replace the general priority queue with a bucket queue
  over quantized elevation. Hydrology takes 2.4 s at 2048 x 2048. Review [7.4].
  - Results: radix buckets use the exact sortable integer representation of elevation and the
    existing tile index tie-break. Windward hydrology took 1.21 s versus 1.64 s in the measured
    baseline, and the exported archive matched the pinned bytes.
- [x] **B-12 Seed streams by name.** Fields use `Seed + 11`, `Seed + 12` and so on, so world 1338's first
  warp field is world 1337's second, and the quality corpus's consecutive seeds are not independent. Derive
  each stream by hashing the seed with the stream's name. It arrives as a new stream version with the offset
  scheme still selectable, or Elderglen's continent is lost. After P1-3. Changes output. Review [7.3].
  - Results: `--seed-streams named` derives each field seed from SHA-256 of the little-endian
    world seed and the field name. Seed 1337 exported identical bytes twice, and seed 1338
    produced a distinct archive. The explicit `legacy` mode reproduced pinned Windward.
- [x] **B-13 Wind direction as an option.** It is fixed west to east and scanned row by row. Changes output.
  Review [7.3].
  - Results: `--wind` accepts four cardinal directions. All four seed-1337 exports verified.
    North-to-south changed moisture in all 12 chunks and kept elevation exact with hydrology
    disabled. West-to-east remains the default scan.
- [x] **B-14 Both: presentation layer.** Only if finer visual boundaries than the gameplay tile are wanted: a
  surface-id layer at four samples per gameplay tile, fed to the client's blend baker, while collision,
  streaming and memory stay at gameplay resolution. After P3-16. Review [3.6] item 5.
  - Decision: the finer authored boundary is optional. The current two-unit terrain and Unity's
    four-sample blend baker satisfy the reviewed scenes. Revisit this if a scene needs a
    distinct surface boundary inside a gameplay tile.
- [x] **B-15 Runtime archive profile.** An export that holds only what the server reads: about 1.1 MB for an
  Elderglen-sized world. After P3-16. Review [6.3].
  - Results: `--runtime` stores biome, danger and the game's eight-bit elevation, along with
    placement metadata, collision, props and any supplied parcels. Original Elderglen shrank from
    20,047,424 to 1,071,373 bytes. The game matched all 4,194,304 tiles and four spawns. Windward
    shrank from 8,361,289 to 1,378,544 bytes, and both game loaders matched every tile, the props
    and all six spawns. Game package update `a5b8b038`.
- [x] **B-16 Wider determinism checks.** Linux is covered by P1-19. ARM64 and more seeds are untested. Review
  [11.2].
  - Results: all eight schema 2 archives across seven seeds matched bytes on Windows x64,
    Linux x64 and Linux ARM64 running under QEMU's Cortex-A72 model. The corpus includes
    named streams, cardinal winds, both dungeon layouts and runtime parcels. CI now runs
    the same corpus on native Windows x64, Linux x64 and Linux ARM64 runners. Both original
    Windows golden archive checks passed after switching their script to the standalone tool.
- [x] **B-17 Game: load the archive activity index.** Carry regions, sites, encounters and template placements
  through `PworldArchiveReader.ReadPlanar` for fixed worlds and registry epochs. Reject invalid references
  and sockets during activation. After P5-10.
  - Done when: both load paths resolve the exported court by its encounter ID and validate the three
    sockets at the archive's tile size. The pinned legacy world still loads.
  - Results: fixed and registry readers resolved `landmark:2` to offset walls and Rotating Arcs,
    with three walkable sockets and six entrances at two units per tile. Both rejected a
    rehashed fixture with an unknown region and one with a bad socket. The pinned legacy
    fixture still loads. Game change `5300c1b1`.
- [x] **B-18 Game: run an authored encounter.** Map archive families and patterns to pinned GameData.
  Activate each encounter on approach, use its threat budget and spawn sockets, and reserve its
  footprint from ambient spawn cells. After B-17.
  - Done when: two signed-in clients approaching one court activate one encounter, enemies emerge at
    the exported sockets, and the Rotating Arcs attack interacts with exported wall collision.
  - Results: two signed-in clients walked to the same court over TCP and triggered one
    activation. Three pinned Storm Warden enemies used the exact sockets within the 18-point
    budget. A projectile from the three-aim Rotating Arcs attack retired against a
    `court-wall` footprint. Ambient spawning skips the encounter footprint. Game change
    `faf3128f`.
- [x] **B-19 Game: discover sites and arena cues in Unity.** Send bounded map-scoped activity discovery
  alongside props and load the matching wall presentation. After B-18.
  - Done when: Unity displays a discovered site and its active arena. Transferring maps clears the old
    activity cues.
  - Results: protocol 84 disclosed the Prism Marker and active Meridian Heart arena from the
    signed-in server. A peer without the capability received terrain, and delayed cues from
    the old admission were discarded. The native Unity editor rendered both labels and the
    court-wall artwork and cleared cues on map change. Captures and logs are in
    `artifacts/backlog/activity-presentation`. Game change `36a9502c`.
- [x] **B-20 Validate direct archive reads in Unity's Mono runtime.** The native editor disagreed with
  the schema 2 content hash of the P6-3 fixture. The .NET server accepted it and streamed tiles and
  props for both Unity captures. Extend B-16 to compare the canonical hash input across runtimes.
  - Done when: the same fixture verifies from both the .NET server and a native Unity editor probe.
  - Results: Mono emitted longer decimal spellings for 12 manifest fields. The reader now
    preserves the exported numeric tokens in the canonical hash input. The published concealment
    fixture verified directly in both runtimes at 2048 × 2048 with six spawns and archived props.
    Both readers produced the same 122,806 canonical manifest bytes and SHA-256
    `EEFA5408FFE3A91F07C9CCBDFAA245104054F61D3F7819A56411EAF016629BB7`.
    The eight-archive determinism corpus also checks canonical manifest digests. Core tests
    passed 574/574, canvas tests 15/15 and the quick generation sweep 30/30. Game change
    `1974fc3c` adds the native editor verifier.

## Open decisions and assumptions

R-3 and R-6 record the selected parcel size and its registry terms.

The review assumes the following unless you say otherwise ([10.3]):

- Registry parcels come first from the game's fixed-outworld preparation (R-2). Parcels from the generator
  follow (B-8).
- Enemies follow the same water rule as players, and an encounter marked `AllowWater` spawns only in
  shallows, reef and streams (P3-7).
- Sites and landings are not placed on glacier. Roads may cross a frozen river (P3-1).
- The density weight of each region is tuning, set when candidate worlds are compared (P4-3).
- If the Elderglen playtest shows too few crossings, adding a ford or a bridge is a terrain change and one
  more pinned archive (P3-10).

[2]: world-generator-review.md#2-what-the-game-uses-today
[3.2]: world-generator-review.md#32-how-05-probably-happened
[3.3]: world-generator-review.md#33-what-the-tile-size-costs
[3.4]: world-generator-review.md#34-consequences-in-the-game
[3.5]: world-generator-review.md#35-industry-norms
[3.6]: world-generator-review.md#36-recommendation
[3.7]: world-generator-review.md#37-world-size
[4.1]: world-generator-review.md#41-the-recipe-is-not-resolution-independent
[4.2]: world-generator-review.md#42-biome-variety-is-narrower-than-the-catalogue
[4.3]: world-generator-review.md#43-terrain-never-blocks-movement
[4.4]: world-generator-review.md#44-every-world-has-the-same-layout
[4.5]: world-generator-review.md#45-regions-ignore-the-landscape
[4.6]: world-generator-review.md#46-points-of-interest-are-paving
[4.7]: world-generator-review.md#47-roads-and-rivers
[4.8]: world-generator-review.md#48-no-hazards
[5.2]: world-generator-review.md#52-model
[5.3]: world-generator-review.md#53-placement
[5.4]: world-generator-review.md#54-prototype-result
[5.5]: world-generator-review.md#55-a-starting-catalogue
[5.6]: world-generator-review.md#56-output-and-hand-off-to-the-game
[6.1]: world-generator-review.md#61-determinism
[6.2]: world-generator-review.md#62-the-reference-reader-accepts-damaged-archives
[6.3]: world-generator-review.md#63-size
[6.4]: world-generator-review.md#64-where-the-contract-is-fragile
[6.5]: world-generator-review.md#65-proposed-schema-version-2
[7.1]: world-generator-review.md#71-a-pass-pipeline
[7.2]: world-generator-review.md#72-content-as-data
[7.3]: world-generator-review.md#73-smaller-items
[7.4]: world-generator-review.md#74-performance
[7.5]: world-generator-review.md#75-tests-and-ci
[7.6]: world-generator-review.md#76-housekeeping
[8]: world-generator-review.md#8-world-management-features
[9.1]: world-generator-review.md#91-generation-features-by-value-for-the-game
[9.2]: world-generator-review.md#92-suggested-order
[10]: world-generator-review.md#10-decisions
[10.1]: world-generator-review.md#101-what-the-checks-found
[10.2]: world-generator-review.md#102-work-each-decision-requires
[10.3]: world-generator-review.md#103-still-open
[11.1]: world-generator-review.md#111-what-was-measured-and-how
[11.2]: world-generator-review.md#112-what-i-did-not-do
