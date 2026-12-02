# Unity World Export and Visual Production Plan

The generator exports schema 1 `.pworld` archives from the native command line
and web atlas. The native exporter also accepts `--schema 2`. BulletHellGame uses a pinned archive for Elderglen Expanse.
The remaining milestones cover improvements to the archive, game integration,
and presentation. Follow the [world-generator checklist](world-generator-todo.md)
for their current order.

## Recommended direction

Keep the generator responsible for the world and Unity responsible for its
presentation. Export the completed world as data, not a screenshot and not just
a seed. Unity imports that data, renders continuous terrain in chunks, and adds
biome-specific materials, foliage, rocks, water, and authored structures.

**A tile is a gameplay sample, not necessarily a visible square or a GameObject.**
Thousands of tiles should share terrain meshes and materials. Trees and rocks
should form believable patches across tiles, not occupy one repeated slot per tile.

Recommended starting point: a stylized 3D world viewed from a top-down/oblique
camera, using a supported Unity 6 LTS release and URP. Target a Windows desktop
build first. These are working assumptions to confirm, not existing requirements.
Verify editor, package, shader, and runtime compatibility before implementation.

Yes, add foliage, but foliage alone will not make the world production-ready.
The biggest gains come from coherent art direction, ground material transitions,
terrain silhouettes, believable shorelines, readable paths, lighting, and then
well-composed vegetation. Finish one small playable area before filling a world.

### Renderer choice

| Approach | Fit for this project | Decision |
| --- | --- | --- |
| Chunked 3D terrain meshes | Explicit control over rectangular maps, construction surfaces, water edges, and tile queries | Recommended baseline; start with conventional meshes and simple materials |
| Unity Terrain | Established terrain authoring and vegetation ecosystem | Consider if a chosen terrain package saves substantial work; first prove sample conversion, tile alignment, holes, and road integration |
| 2D Tilemap with authored transition tiles | Good for a deliberately pixel-art or painted 2D game | Choose instead if the camera/art target is 2D; archive and gameplay data remain reusable |

Do not build multiple renderers in parallel. Reuse established Unity tooling and
compatible vegetation/water packages where they meet the requirements; do not
start by writing a custom foliage renderer, navigation engine, or water simulator.

## Existing foundation

- [WorldGenerationResult](../src/ProceduralWorld.Core/World/WorldGenerationResult.cs)
  already groups `Map`, optional `Gameplay`, and optional `Hydrology`. This is the
  export boundary, using only a successfully completed result.
- [WorldMap and WorldTile](../src/ProceduralWorld.Core/World/WorldMap.cs) provide a
  row-major grid with biome, elevation, temperature, moisture, shore distance,
  river flow, slope, and danger. Explicit canonical tile serialization currently
  uses 11 bytes; in-memory struct layout is not the file format.
- [Biomes](../src/ProceduralWorld.Core/World/Biomes.cs) already include forests,
  wetlands, drylands, mountain environments, dangerous interior environments,
  and constructed surfaces. `Stream` is water **and passable**; water flags alone
  must not decide movement or foliage placement.
- [Gameplay generation](gameplay-generation.md) supplies physical scale,
  traversal/clearance, regions, reservations, landings, routes, crossings,
  progression landmarks, sites, and static encounter metadata.
- [WorldHydrology](../src/ProceduralWorld.Core/World/Hydrology/WorldHydrology.cs)
  supplies headwaters, mouths, confluences, lake anchors, lake surface elevations,
  outlets, and summary counts. It does not publish dense drainage receivers,
  per-tile lake membership, or complete river centerlines.
- [WorldRenderer](../src/ProceduralWorld.Core/Rendering/WorldRenderer.cs) creates
  diagnostic RGBA images. Keep it for the atlas and export thumbnails, not as the
  final Unity ground texture.
- [The core project](../src/ProceduralWorld.Core/ProceduralWorld.Core.csproj)
  targets .NET 10. Do not assume its assembly or dependencies can run in Unity.
  A portable archive avoids making generator porting a prerequisite.

The map fingerprint identifies generation options and terrain fields. It does
not cover every gameplay and hydrology record in the export. The native .NET
build reproduced the browser-generated Elderglen terrain fingerprint and all
4,194,304 tiles. All 512 binary terrain and gameplay entries matched, and the
metadata matched after normalizing line endings. The archive hashes differed.
The result covers this recipe. See the [determinism measurements](world-generator-review.md#61-determinism).

## 1. Proposed presentation architecture

```text
Completed WorldGenerationResult
          |
          v
Engine-independent archive writer --> .pworld file
                                          |
                                          v
                              Portable validated reader
                                          |
                                          v
                              Unity world-data asset
                                          |
                       +------------------+------------------+
                       v                  v                  v
                 Terrain chunks     Gameplay queries    Feature anchors
                       |
                       v
             Versioned Unity biome/art catalog
                       |
                       v
             Materials, water, foliage, structures
```

- Keep generation and archive serialization free of Unity references.
- Keep the reader small and compatible with the selected Unity runtime profile;
  confirm its JSON/compression dependencies with an actual Unity build.
- Import files in the Unity Editor first and bake runtime chunk assets. Loading
  arbitrary archives in a shipped game is a later feature, not an initial blocker.
- Keep meshes, textures, prefabs, material recipes, and Unity asset references
  in Unity. The archive uses stable data IDs, not Unity GUIDs or asset paths.
- Retain a runtime grid-query layer for biome, danger, region, traversal, and
  world-to-tile inspection independently of mesh detail and visual quality settings.

## 2. Portable archive contract

The schema 1 `.pworld` format is a ZIP container with a JSON manifest and
individually compressed binary chunks. A gameplay export with hydrology has
entries such as these:

```text
manifest.json
chunks/0000_0000/terrain.bin
chunks/0000_0000/gameplay.bin
chunks/0001_0000/terrain.bin
...
metadata/gameplay.json
metadata/hydrology.json
```

### Manifest and encoding

- Record archive schema version, generator version, gameplay layout version when
  present, fingerprint format/version and value, exporter version, and full
  generation options/profile. Do not reconstruct omitted options from new defaults.
- Specify dimensions, chunk coordinates and valid edge sizes, row-major ordering,
  byte order, field offsets/types, quantization scales, enum/flag mappings, and
  required versus optional layers. File enum IDs become a compatibility contract;
  do not silently reinterpret them after reordering a C# enum.
- Record physical extent, tile spacing, vertical scale, sea-level convention,
  coordinate orientation, origin, and the surface sampling convention.
- Include an entry index with uncompressed sizes and SHA-256 checksums. Give the
  archive a logical content hash covering canonical metadata and payload hashes,
  excluding the hash itself and volatile timestamps. A hash detects corruption,
  and reproducible ZIP bytes support pinned releases.
- Preserve quantized tile fields exactly using field-wise encoding. Existing
  canonical serialization is a useful reference, not permission to dump struct
  memory or permanently couple archive and fingerprint versions.
- Preserve gameplay clearance, connectivity, region IDs, reservations, and the
  parameters needed to interpret them. Preserve all published landings, graph
  nodes/edges, ordered routes, crossings, landmarks, regions, sites, encounters,
  spawn points, and quality metadata. Define stable IDs and validate references.
- Preserve all currently published hydrology records. Missing gameplay or disabled
  hydrology must be explicit states, not indistinguishable empty/corrupt files.
- Do not export timing/progress data as world identity, generator scratch buffers,
  per-tile JSON objects, or a full-resolution preview image.

Start with 128 by 128 source-cell data chunks and support partial edge chunks.
This is a tunable first format choice, not a proven rendering optimum. Rendering,
collision, and foliage chunks may use different groupings and detail levels.

At 4096 by 4096, 11 terrain bytes per cell are **176 MiB uncompressed**. The
currently documented nine gameplay bytes per cell add **144 MiB**, before sparse
metadata, runtime objects, textures, or meshes. Compression does not remove the
decoded memory cost. Stream and validate entries incrementally, and avoid
simultaneous whole-world object, byte-array, base64, and mesh copies.

### Coordinate and height contract

The existing `WorldExtent` describes the longest edge, not a tile count in meters.
For gameplay exports, use its physical dimensions; terrain-only exports must
provide an explicit extent rather than silently borrowing gameplay defaults.

Proposed centered Unity mapping, with one game world unit treated as one meter:

```text
tileSize = WorldExtent / max(width, height)
Unity X  = (tileX + 0.5 - width / 2.0) * tileSize
Unity Z  = (height / 2.0 - tileY - 0.5) * tileSize
Unity Y  = (elevation - seaLevel) * heightScale
```

Here grid coordinates identify cell centers, source rows increase toward Unity
negative Z, and the ocean surface is at Unity Y = 0. Store the convention in the
manifest and test the inverse, corners, boundaries, and rectangular worlds.

`heightScale` is a new presentation/import decision, not an existing promise that
normalized elevations are meters. Agree it before movement validation. Source
slope/clearance guarantees do not automatically imply Unity character walkability
after arbitrary vertical exaggeration or mesh smoothing.

Terrain vertices are not the same thing as tile-center samples. Define one
reconstruction rule with global neighbor samples/halos, identical shared edge
heights and normals, and protected road/court surfaces. Record its bake version.
Reject or revise reconstructions that invalidate required movement routes.

### Import reliability

- Fail clearly on unsupported required schema/features; never silently import a
  partial playable world. Unknown optional visual recipes may use a conspicuous
  diagnostic fallback without changing gameplay semantics.
- Validate lengths with checked arithmetic, dimensions, entry counts, total
  expanded size, per-entry size, checksums, finite values, and record references.
- Reject duplicate entries, unsafe paths, and unreasonable expansion sizes before
  extraction/allocation. Never extract archive-controlled paths outside staging.
- Import into staging, commit atomically, and leave the previous world intact on
  errors or cancellation. Keep art overrides separate from regenerated assets.
- Maintain reference fixtures consumed by both the .NET reader and Unity tests;
  round trips must compare fields and metadata, not only a thumbnail/fingerprint.

## 3. Make tiles look like a world

### Terrain and ground materials

- Render shared chunk meshes rather than one cube, quad object, renderer, or
  material instance per tile. Preserve an optional tile-grid debug overlay.
- Use a small coherent material library with world-space texture scale, normal
  detail, and roughness. Combine broad regional variation with local detail so
  repetition is not visible and every tile does not become a random color square.
- Derive continuous material weights from elevation, moisture, slope, and nearby
  biome boundaries. Use normalized blend masks with chunk-edge padding. Sample
  categorical IDs without interpolation; do not mistake biome ID values for weights.
- Give steep rock faces a projection/material strategy that avoids stretched
  ground UVs. Use geometric detail where silhouette needs it, not everywhere.
- Keep roads, courts, and inlays readable with explicit construction masks and
  fitted road surfaces. Visual blending must not widen water barriers, erase a
  crossing, or change the authoritative biome and traversal layers.

### Biome recipes

Create a Unity-authored biome catalog, likely ScriptableObject assets after
compatibility verification. Each recipe defines ground materials, texture scale,
plant/rock families, density per square meter, patch size, allowed slope and
moisture, spacing, scale/color ranges, LODs, and collision policy.

The rows below are art groups over existing biome IDs, not new gameplay biomes.

| Existing biome group | Ground and shape language | Foliage and props |
| --- | --- | --- |
| Grassland, Savanna, Shrubland | Grass/dirt blends, dry patches, exposed stone | Grass clumps, flowers, low shrubs, sparse appropriate trees |
| TemperateForest, Rainforest, BorealForest | Leaf litter, moss, roots, darker soil | Distinct broadleaf/tropical/conifer silhouettes, understory, fallen wood; vary density |
| Beach, RockyShore, SaltMarsh | Wet/dry sand, pebbles, rock shelves, mud | Beach grasses, driftwood, reeds; keep tidal/water edges plausible |
| Marsh, Stream, River, Lake | Mud/gravel banks and shallow bed detail | Reeds and bank plants, sparse aquatic detail; preserve stream wading |
| Desert, Badlands | Sand, gravel, banded exposed rock | Sparse dry shrubs and rock clusters; no generic green ground cover |
| Tundra, AlpineMeadow, RockyMountain | Lichen, low turf, scree, bare rock | Low shrubs, alpine flowers, boulders; altitude-dependent tree exclusion |
| SnowPeak, Glacier | Snow coverage, exposed rock, ice | Very sparse props; strong silhouettes and surface detail instead of foliage |
| AshWaste, Volcanic, Blightlands | Ash, basalt, cracked/corrupted ground | Charred wood, unusual sparse plants, authored accents; restrained emissive effects |
| DeepOcean, Ocean, ShallowWater, CoralReef | Depth-colored water and readable seabed near shore | Local reef assets only where visible; no land foliage |
| AncientRoad, RiverBridge, RuinCourt, MeridianInlay | A consistent weathered stone construction kit | Edge dressing and landmark architecture outside protected movement footprints |

### Placement, not random clutter

- Build vegetation in layers: large silhouettes, shrubs/rocks, then ground cover.
  Use clustered patches, clearings, and transition zones. More instances are not
  automatically better art.
- Choose candidate density in physical area, not per source tile, so a resolution
  increase does not multiply the forest. Resolution changes can still alter the
  generated geography; identical worlds across resolutions are not promised.
- Use a tested spatial sampler and documented deterministic hash/random scheme
  keyed by world identity, recipe version, and global spatial coordinates. Avoid
  one mutable global random stream and runtime-specific random/hash defaults.
- Sample neighboring chunks for spacing, use stable ownership at boundaries,
  and test reverse/random load order. No duplicate trees or empty chunk-edge strips.
- Build a decoration exclusion mask from actual road widths, crossings, landings,
  entrances, court play space, and encounter arrival/retreat/spawn footprints.
  Test each object's full footprint plus actor clearance, not just its center tile.
- `NoSpawn` restricts hostile spawning; it is not a universal no-decoration flag.
  Ordinary network roads remain encounter-eligible but still need clear movement.
- Grass and small dressing start nonblocking. Solid trunks, boulders, and buildings
  require a versioned obstacle layer, updated navigation/query behavior, and a
  repeat of route, arena, landing, and spawn-clearance validation. They are not
  harmless visual additions merely because they sit off the main road.
- Keep canopy and foreground props from hiding the player, enemies, or exits.
  Evaluate camera-aware fading/cutaways separately from collision.
- Give interactive objects stable IDs independent of chunk load order and LOD.
  Store harvested/destroyed state in a separate save delta keyed to the world and
  placement versions; cosmetic reimports must not silently reset player changes.

### MMORPG streaming, fog of war, and multi-client foliage

For a multiplayer game streaming chunks under fog-of-war constraints:

1. **Two-player identical foliage contract**:
   - **Solid, harvestable, and blocking entities** (trees, harvestable nodes,
     boulders) must have stable IDs and positions baked into the world/chunk data
     or generated from a strictly deterministic spatial hash of world identity,
     chunk coordinate, and recipe version.
   - **Non-blocking ground cover** (grass, small flowers, gravel) can be generated
     purely client-side from the same deterministic coordinate hash and biome
     catalog version, guaranteeing that Player A and Player B standing on the same
     tile observe the exact same species, clusters, and offsets without network traffic.
   - Graphics settings (e.g., foliage density sliders) must only cull cosmetic
     grass/clutter; they must never cull collision obstacles, cover, or line-of-sight
     blockers.
   - World state mutations (e.g., Player A cuts down a tree) replicate via the
     server as entity delta events (e.g., `DestroyObject(objectId, worldRevision)`).
     When Player B enters the chunk later, the server sends the current chunk state
     with that object already removed or fallen.

2. **Fog of war and streaming authority**:
   - **Authorized vs. resident vs. visible**: The server streams chunk terrain and
     active entities only for chunks within the player's network interest radius.
     Fog of war (explored vs. visible vs. shrouded) is evaluated on the client
     (or masked by the server if anti-cheat/map-reveal prevention is required).
   - If map secrecy is mandatory, unexplored chunks must not be sent to the client
     ahead of time; the chunk archive format must support single-chunk payloads
     that can be served individually by an MMO game server.
   - Chunk edge stitching must remain seamless even when neighboring chunks stream
     in asynchronously or in arbitrary order. Halo samples or deterministic border
     rules ensure identical vertex heights and normal calculations.

### Water and constructed features

- Use a shared ocean level and individual lake surface elevations, not one plane
  at sea level for every water body. Add bank transitions, restrained foam,
  shallows, and consistent flow direction where data supports it.
- A river-flow scalar plus sparse confluences is not a complete river mesh. Before
  polished water, define whether elevation represents bed or surface in each
  case, and export missing lake footprints/membership, channel connectivity,
  surface profiles, widths, and flow directions as needed. Prefer retaining these
  at generation time while relevant drainage data still exists.
- Version additions explicitly. Keep the first archive faithful to current data;
  do not invent precise river geometry in the importer and call it authoritative.
- Render water under constructed crossings where appropriate; a road biome can
  replace the visible channel classification. Preserve wadeable shallow streams.
- Fit road ribbons/stone modules to exported ordered paths and widths. Build
  intersections and bridge transitions without cracks, overlap flicker, or steps
  exceeding character limits. Rails and supports must respect usable clearance.
- Turn landmark/site anchors into authored kits with matching footprints and
  entrance sockets. Prototype the Wayfarer Gate first, then Resonance Terraces
  and Meridian Heart. Static encounter metadata is not a combat implementation.

### Art and presentation

Create a reference board and one coherent licensed asset set. Agree camera
distance, scale, palette, silhouette style, texture density, and lighting before
purchasing or producing all biome assets. Record licenses and redistribution
limits; keep third-party source art out of public archives and commits where required.

Use a main directional light, intentional ambient lighting, shadows, restrained
fog/color grading, vegetation wind, and local environmental audio. Tune from the
actual gameplay camera. Ambient occlusion, dense transparency, particles, and
extra shadow casters must earn their measured cost. Avoid hiding poor terrain
transitions under fog, bloom, or foliage.

## 4. Incremental delivery

The fixed outworld, schema 1 exporter and reader, and atlas archive workflow are in use. Milestones 4 through 8 describe follow-up presentation work.

### Milestone 0. Shipped reference world

- Elderglen Expanse spans 2048 by 2048 tiles at 0.5 world units per tile.
- The game pins the landmark-pad archive and streams the resulting map to the Unity client.
- Treat 60 FPS at 1080p as a provisional target for future visual work.

### Milestone 1: Archive exporter and reference reader (Completed)

- Specified schema v1 and created engine-independent `WorldArchiveWriter` and `WorldArchiveReader` in `ProceduralWorld.Core.Archive`.
- Packed chunked `.pworld` ZIP container with `manifest.json`, 11-byte `terrain.bin` tile records, and `metadata/` JSON entries for gameplay and hydrology. The `gameplay.bin` tile records use 9 bytes with an 8-bit reservation field by default. With `layers.gameplayReservationBytes` set to `2`, all gameplay chunks use 10-byte records with a little-endian 16-bit reservation field.
- The optional `collision.bin` contains one byte per tile in row-major order. Bits `0x01`, `0x02`, and `0x04` block walking, bullets, and sight. The manifest's `collisionSha256` verifies this plane. The base `contentHash` continues to cover the terrain, gameplay, and hydrology entries so older readers can verify those entries and load the archive.
- The optional `metadata/traversal.json` carries the version 1 traversal catalogue. It maps biome names to movement multipliers. Zero blocks walking, and values between zero and one slow movement. Biomes omitted from the table use their original rules. The entry can travel with an existing archive while preserving its manifest and base content hash.
- The manifest `catalogues` maps biome, obstacle archetype and region theme IDs to archive-local indices.
  Version 1 exports keep the original terrain byte assignments defined in `catalogue/biomes.json`.
  The reader resolves labelled terrain indices by ID. Archives without this manifest field use the frozen
  version 1 mapping.
- New exports carry `metadata/catalogues.json`, a versioned snapshot of obstacle sizes, compound
  footprints, collision and height classes, tags, variants and rotations. The manifest's
  `catalogueSha256` covers that entry, and the snapshot binds the archived traversal table by digest.
  Readers use the archive's obstacle definitions even when local definitions differ.
- The planar encoder packs each chunk's named terrain and gameplay fields as planes. Descriptors
  declare sample type, whole-world resolution, encoding and whether a reader must understand the
  field. Unknown optional fields with supported framing can be skipped. Delta planes predict from
  the left sample or from above at the start of a row, and use byte lanes for multi-byte values.
  The lossless profile retains the exact original slope and shore values.
- Schema 2 requires named planes, a catalogue snapshot, an explicit fingerprint format, and every
  generation option. The content hash is SHA-256 over the UTF-8 domain marker `pworld-schema-2`
  followed by a zero byte, the 32-byte payload digest, and the compact manifest JSON with an empty
  `contentHash`. The payload digest uses the legacy ordered chunk digests and raw gameplay and
  hydrology metadata. The manifest binds the snapshot and collision checksums. The snapshot binds
  the traversal table. ZIP timestamps, creator platform and file attributes use fixed values.
- `ProceduralWorld.Archive` targets .NET Standard 2.1. Its `WorldArchiveDataReader` verifies the file
  and exposes decoded tiles, gameplay metadata, traversal, collision, and catalogue data to clients.
  The generator builds its traversal and region objects from those decoded records.
- Chunks with placed objects can declare an `objects.bin` with a count and SHA-256. Each 28-byte
  little-endian record stores a 64-bit stable ID, 16-bit archive archetype index, binary32 X, Z, rotation
  and scale, and a 16-bit variant. The ID comes from the stable archetype name and coordinates, so
  sorting or renumbering catalogue entries preserves it. A full read rasterizes the archived footprints
  and checks that their walking, bullet and sight masks match the collision plane. Object entries require
  the shared reader with object support. Archives without object entries remain supported.
- Use `dotnet run --project src/ProceduralWorld.Tool -c Release -- repack source.pworld output.pworld metadata/traversal.json catalogue/traversal.json` to attach the table. The command writes a new archive and copies all untouched entry contents byte for byte.
- Added native CLI command: `dotnet run --project src/ProceduralWorld.Bench -c Release -- --export [path]`.
- Implemented and verified comprehensive tests in `WorldArchiveTests`:
  - 100% field-wise round trip equality on all 11 tile fields and all gameplay/hydrology structures.
  - Bit-for-bit fingerprint preservation: `WorldFingerprint.Compute(map)` matches before and after archive round trip.
  - Streaming single-chunk reads (`ReadChunk`) without full world decompression for MMO/fog-of-war streaming.
  - Validation: rejection of missing manifest, unsupported schema versions, corrupted chunk checksums, unsafe path traversals (Zip Slip), and oversized allocations.
  - Content hash determinism: identical world produces identical content hash.

### Milestone 2. Server import and Unity rendering

- The server validates the pinned archive through `WorldMapValidation.ReadFixedOutworld`.
  `PworldArchiveReader` reads biome, danger, elevation, landings and landmark pads for game use.
- Unity's `TileWorldRenderer` renders streamed map chunks. The game builds parcels and
  spawn cells from the imported terrain. See the [current consumer contract](world-generator-review.md#2-what-the-game-uses-today).

### Milestone 3: Atlas export and load workflow (Completed)

- Implemented in-browser `.pworld` export and import directly in the atlas UI:
  - Sidebar section **World Archive** with **Export .pworld** and **Load .pworld** buttons.
  - Export packages the last successfully generated `WorldGenerationResult` using `WorldArchiveWriter` with chunked binary encoding, progress reporting (`WorldArchiveExportProgress`), and streaming browser download via `downloadStream` without base64 heap bloating.
  - Safe size boundary: worlds > 2048x2048 suggest native CLI export to avoid WASM memory limits.
  - Import (`Load .pworld`) unpacks archives using `WorldArchiveReader`, validates cryptographic integrity and schema versions, hydrates terrain, gameplay, and hydrology layers, updates all sidebar controls, directories, and stats, and redraws the canvas.
  - Rebuilding or cancelling does not mix previous maps with modified inputs.
  - Automated Playwright browser tests (`artifacts/browser-checks/check-export-import.cjs`) and unit tests verified end-to-end export and round-trip load in headless Edge.

### Milestone 4: Playable chunk terrain

- Replace the diagnostic surface with shared-edge terrain meshes and bounded
  active chunks. Include a camera, directional light, and a basic character probe.
- Keep colliders near the player, limit upload/build work per frame, and define
  render/physics/query sampling agreement. Start with simple material families.
- Verify character slope/step behavior, borders, diagonal motion, and water rules.
  Traverse every landing approach, the regional loop, both main routes, and each
  court entrance. Check collider/render agreement at chunk boundaries.
- **Done when:** the test world is navigable at the agreed scale with no cracks,
  invisible steps, invalid shortcuts, or newly blocked required paths.

### Milestone 5: One polished biome slice

- Finish grassland/temperate forest plus one road and water edge with a coherent
  small asset kit. Start with a few ground materials, several tree silhouettes,
  shrubs, grass clumps, and rocks; use real licensed or original assets.
- Add blended ground, clustered nonblocking dressing, wind, lighting, and basic
  player-occlusion handling. Keep unsupported water shapes diagnostic until the
  next milestone supplies their data.
- Capture before/after views at gameplay distance and close range. Run the same
  movement tests with decoration on and off, and record frame/memory costs.
- **Done when:** this limited area meets the chosen visual reference and budget
  in a standalone build. This is the visual quality bar for the rest of the world,
  not a claim that the entire game is production-ready.

### Milestone 6: Water, roads, and landmark kits

- Add the minimum missing generator/export water data, with explicit schema and
  generator/fingerprint version changes where their contracts actually change.
- Finish lake surfaces, channels, junctions/outlets, shores, bridges, road joins,
  and one fitted landmark kit before expanding to all progression landmarks.
- Validate water continuity across chunks, water beneath crossings, wading,
  entrance sockets, route clearance, and collider fit at actual player size.
- **Done when:** the showcase's water and built features read coherently and
  remain traversable; incomplete feature types fail visibly or stay unsupported.

### Milestone 7: Biome expansion and validated obstacles

- Extend the recipe catalog by groups: coast/wetland, dryland, cold/mountain,
  then dangerous interior. Add one group per reviewable increment.
- Add solid vegetation/structure obstacles only with the obstacle/query contract
  and clearance checks. Establish stable instance IDs and a save-delta prototype
  before making decoration harvestable or destructible.
- Test every biome, transitions, wet/dry and altitude constraints, chunk-order
  determinism, and many fixed seeds. Tune readability, not just instance density.
- **Done when:** all supported biomes have intentional recipes or an explicitly
  documented fallback, with no new navigation or encounter-footprint violations.

### Milestone 8: Large-world and release hardening

- Profile 512 by 320, an intermediate size, and 4096 by 4096 imports and traversal.
  Separate archive IO, decode, mesh/collider creation, asset loading, and GPU cost.
- Tune chunk sizes, LOD transitions, instancing, culling, texture budgets, shadow
  distances, pooling, and prefetch/unload hysteresis. Use physical view distances;
  fixed source-chunk counts cover different areas at different raster resolutions.
- Keep runtime memory proportional to active chunks. Consider Addressables or
  another established content pipeline when measured loading needs justify it.
  Do not require a whole-world mesh, scene hierarchy, collider set, or navmesh.
- Use an established navigation solution if needed, but validate it against the
  exported movement rules. Bound any navigation baking/loading by active area.
- Test reimports, schema compatibility, missing assets, cancellation, fast camera
  travel, unload/reload, low quality settings, and a standalone IL2CPP build where
  selected. Test another platform only if it is part of the agreed release target.
- **Done when:** recorded frame-time, peak memory, load latency, visual, traversal,
  and licensing gates pass on the named minimum hardware.

## 5. Verification and quality gates

| Area | Required evidence |
| --- | --- |
| Data fidelity | Field/metadata equality, optional-layer cases, stable IDs, native/Unity shared fixtures, actual browser-export import |
| Coordinate fidelity | Rectangular map, all corners, center/inverse lookup, half-cell alignment, physical width, sea and lake levels |
| Safety | Bounded allocation, corrupt/truncated archive rejection, invalid sizes/paths/IDs, atomic cancelled/failed reimport |
| Determinism | Same world and catalog reproduce placement; different chunk loading order/LOD does not change logical objects |
| Gameplay | All landing routes, loop and inward paths, courts/entrances, wadeable streams, spawn and actor-footprint checks |
| Visuals | Ground/normal/foliage continuity at chunk edges; biome transitions; no obvious repetition, floating props, hidden player, or broken bridges |
| Performance | Standalone build CPU/GPU timings, frame-time percentiles and worst streaming hitches, managed/native/GPU peak memory, archive/load sizes |
| Production hygiene | Asset licenses, consistent art settings, versioned catalogs/bakes, readable errors, build compatibility, reproducible test worlds |

Treat 60 FPS at 1080p as a provisional 16.7 ms frame budget, not a measured result.
At Milestone 0, name the hardware and set RAM/VRAM, load-time, and hitch limits.
At Milestone 5, measure the small slice before setting world-wide foliage density.
Lower quality should reduce visual detail, never move roads, colliders, or saved
interactive objects. A production-ready environment still does not constitute
finished combat, networking, quests, accessibility, or a shipped game.

## 6. Scope boundaries and next increment

Defer generation inside Unity, seamless infinite generation, multiplayer world
editing, dynamic fluid simulation, full dungeon interiors, and a custom vegetation
rendering engine. The current generator creates complete finite worlds; streamed
Unity rendering does not make generation chunk-local or infinite.

The likely expensive work is art consistency, surface/physics agreement, missing
water geometry data, and large-world streaming, not writing the first download
button. Protect existing gameplay guarantees throughout those changes.

Follow the [world-generator checklist](world-generator-todo.md) for archive
and integration work before expanding the visual production milestones.

Related contracts: [gameplay generation](gameplay-generation.md),
[regional roads](road-network.md), [regional content](regional-content.md), and
[watershed generation](watershed-generation.md).
