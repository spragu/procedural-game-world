# Bullet Hell MMO: World Streaming, Visual Quality, and Open Clients

An implementation roadmap for a C# server and Unity client

**Version:** 1.0 — planning document\
**Prepared:** September 7, 2026\
**Status:** Proposed architecture and phased implementation plan; no repository audit or implementation has been performed for this document.

This plan captures the direction discussed so that development can resume later without losing the reasoning behind it. It preserves the existing procedural tile generator and C# investment, introduces a more detailed Unity presentation, limits disclosure of unexplored world data, and makes the game approachable for people building their own clients in other languages.

Names of components, message types, fields, and configuration values below are proposals. They should be adapted to the existing code rather than used as a reason to rewrite working systems.

## Contents

1. [Vision and design decisions](#1-vision-and-design-decisions)
2. [Architecture and ownership](#2-architecture-and-ownership)
3. [The portable world data contract](#3-the-portable-world-data-contract)
4. [Turning the tile world into a detailed environment](#4-turning-the-tile-world-into-a-detailed-environment)
5. [Streaming and information disclosure](#5-streaming-and-information-disclosure)
6. [Combat, prediction, and authoritative gameplay](#6-combat-prediction-and-authoritative-gameplay)
7. [Custom clients and learning to program](#7-custom-clients-and-learning-to-program)
8. [Phased implementation roadmap](#8-phased-implementation-roadmap)
9. [Performance and bandwidth planning](#9-performance-and-bandwidth-planning)
10. [Validation and development tools](#10-validation-and-development-tools)
11. [Persistence and operations](#11-persistence-and-operations)
12. [Risks and decisions to resolve](#12-risks-and-decisions-to-resolve)
13. [First implementation backlog and handoff](#13-first-implementation-backlog-and-handoff)
14. [Glossary](#14-glossary)
15. [Technical references](#15-technical-references)

## 1. Vision and design decisions

### 1.1 The product we are building

The game should work as a compelling bullet hell MMO and as a place where people can learn programming by understanding and extending a real networked game.

The official Unity client should eventually present an attractive 3D environment with continuous ground surfaces, blended materials, shaped boundaries, landmarks, and authored scenery. The server should retain a comparatively simple representation suited to movement, collision, visibility, combat, and persistence.

A beginner should be able to connect a much simpler client, draw the disclosed world as colored squares, move a character, and gradually add features. That client should not need to reproduce Unity's shaders or port the procedural generator to participate in the game.

The shared foundation is the meaning of the world and its protocol. The official client's visual sophistication is an additional layer.

### 1.2 Decisions established by this plan

| Decision | Direction | Reason |
| --- | --- | --- |
| Main engine | Continue with Unity | The proposed streaming does not require an engine migration. |
| Server implementation | Preserve C# libraries and authoritative server logic | Existing investment should support the new system. |
| Procedural generation | Keep the current tile generator as the starting point | It already provides useful world structure. |
| World representation | Use engine-independent terrain and gameplay data | Multiple clients can understand it. |
| Visual presentation | Generate Unity meshes, materials, and scenery from disclosed data | Tile-based logic does not require square-looking graphics. |
| Large visual assets | Install or download reusable assets and cache them separately | Detailed artwork should not be resent for every chunk. |
| Exploration | Let the server authorize disclosure of instance layout | A visual fog effect alone cannot protect data. |
| Custom clients | Treat them as a supported product capability | Learning and experimentation are explicit goals. |
| Automation | Establish a separate policy from custom-client support | A custom client is not necessarily a bot. |
| Security boundary | Server decisions and withheld information | Client code, rendering, and local memory are under the player's control. |

An Unreal client could be added later without moving the C# server, provided it implements the same application protocol. Porting the existing game to Unreal is not a prerequisite or a phase in this plan.

### 1.3 What “streaming terrain” means here

There are several operations that are easy to confuse:

| Operation | Example | Responsibility |
| --- | --- | --- |
| Asset distribution | Download a grass texture and a ruin mesh | Installer or asset delivery system |
| Asset residency | Load a cached texture into memory | Client asset manager |
| Layout disclosure | Receive which surfaces and obstacles occupy an authorized area | Game server and world protocol |
| Scene construction | Build a ground mesh and place scenery | Client presentation |
| Live replication | Receive moving enemies and active projectiles | Game server and entity protocol |

The normal terrain stream consists of IDs, samples, flags, and placements. It does not require the server to render a new high-resolution ground image for each area.

A client may construct a small texture containing blend weights and upload it to its GPU. That is a local rendering step. The detailed grass, dirt, and stone images can be reused across many chunks.

### 1.4 The limits we should design around

Anything a client receives can be inspected and retained. Clearing a cache, unloading a scene, encrypting a file with a client-accessible key, or drawing fog over an area does not erase knowledge from a modified client.

World streaming can restrict advance knowledge of a new layout. It cannot guarantee that a persistent shared overworld remains unmapped. Players can explore, record, and combine observations.

Map secrecy also cannot prevent a bot from acting on the information available during ordinary play. A bot may use the same collision and projectile information needed by a legitimate client.

The achievable goals are therefore specific:

- Withhold layout and encounter information until the disclosure policy permits it.
- Prevent clients from inventing authoritative movement, damage, rewards, or inventory changes.
- Make automated exploitation harder to scale and easier to investigate.
- Preserve fair loading and combat behavior for normal players.
- Provide clear, supported boundaries for experimentation.

### 1.5 First release boundaries

The first complete version should support one representative outdoor biome, one small procedural dungeon, the existing movement/combat model, and two clients with different visual complexity.

Defer arbitrary destructible terrain, stacked walkable floors, a new physics engine, seamless planet-scale coordinates, a custom virtual-texturing system, and a universal mod loader. Introduce any of those only when a concrete gameplay requirement justifies the extra scope.

An attractive environment is a feasible goal, but “AAA quality” should be translated into observable requirements at the actual gameplay camera: coherent materials, appealing composition, readable combat, stable frame times, convincing boundaries, and controlled repetition.

## 2. Architecture and ownership

### 2.1 Data flow

```mermaid
flowchart TD
    Generator["C# world generator"] --> World["Authoritative world"]
    Inputs["Validated player inputs"] --> Simulation["Server simulation"]
    World --> Simulation
    World --> Policy["Per-connection disclosure policy"]
    Simulation --> Policy
    Policy --> Protocol["Portable messages"]
    Protocol --> Cache["Client world and entity state"]
    Cache --> Unity["Unity presentation"]
    Cache --> Reference["Simple reference client"]
    Assets["Reusable art assets"] --> Unity
```

The generator and simulation know the real world. The disclosure policy constructs an allowed view for each connection. Clients receive that view, maintain local state, and choose how to present it.

The protocol is not a serialized Unity scene and is not the in-memory C# object graph.

### 2.2 Logical component boundaries

These are responsibilities, not a requirement to create a separate project or service for every row.

| Component | Owns | Must avoid |
| --- | --- | --- |
| World model | Cells, terrain surfaces, canonical collision, static objects | Dependencies on Unity rendering |
| Generator | Topology, biomes, rooms, semantic anchors, server generation state | Requiring every client to run generation |
| Server simulation | Movement, combat, AI, object state, rewards | Accepting client claims as authoritative outcomes |
| Disclosure service | Terrain patches and entities authorized for each connection | Sending a full snapshot and relying on client hiding |
| Protocol definitions | IDs, fields, encoding rules, versions, error behavior | Engine objects or implicit C# serialization conventions |
| Transport adapters | Delivery, framing, authentication integration, channel behavior | Embedding world or combat policy in transport code |
| Client core | Decoded world state, patch merging, entity state, prediction support | Requiring high-end graphics to understand gameplay |
| Unity presentation | Meshes, materials, scenery, effects, asset lifetime | Creating independent gameplay collision by accident |
| Reference clients | Small readable examples in another language | Becoming a second full game engine before the basics work |

Preserve existing libraries where their responsibilities already match this structure. Introduce adapters around coupled code before considering replacements.

Shared C# code can be useful between the server and official client. However, the public specification must remain sufficient for an implementation that cannot reference those assemblies.

Before changing target frameworks, verify the Unity version and the compatibility of the libraries currently shared with it. This plan does not assume that every modern .NET API is available inside the existing Unity build.

### 2.3 Ownership of three different kinds of geometry

**Gameplay geometry** determines movement, projectile obstruction, line of sight, and interaction reach. The server owns the authoritative answer.

**Presentation geometry** provides visual detail: bevels, roots, small stones, wall ornament, grass, and surface displacement. It may be generated or simplified independently when it does not change gameplay.

**Prediction geometry** is the client's local approximation used to make movement responsive. It must be derived from the disclosed authoritative representation and follow documented rules.

A decorative rock that does not block anything can be client-generated. A boulder that blocks a corridor needs an authoritative footprint. Its mesh can differ between clients, but the blocked space must not.

### 2.4 Separate partition sizes

Do not force every subsystem to use the same cell size.

| Partition | Purpose | Possible starting point |
| --- | --- | --- |
| Gameplay tile | Generation and terrain semantics | Existing generator resolution |
| Storage chunk | Indexing and persistence | 32 × 32 tiles as an experiment |
| Render chunk | Mesh construction and culling | Initially match storage chunks |
| Disclosure region | What can be revealed together | A patch, a room section, or a room |
| Simulation bucket | Efficient nearby-entity queries | Sized to interaction and projectile workloads |

A single chunk may cross a closed dungeon door. Sending all of it would disclose both sides, even if the renderer covers one side with fog. Storage convenience must not silently decide exploration policy.

## 3. The portable world data contract

### 3.1 Start from explicit meaning

The minimum terrain contract should answer:

1. Which instance and world epoch does this data belong to?
2. Which area does it describe?
3. Which cells are included and which remain unknown?
4. What surface occupies each disclosed cell?
5. Which gameplay boundaries apply there?
6. Which static objects are disclosed?
7. What version of the local data does the update replace or extend?

Optional visual data can add heights, material blending, variation, and scenery anchors. Keep required gameplay fields identifiable so simple clients can ignore cosmetic extensions safely.

### 3.2 Proposed identifiers and conventions

| Item | Proposed rule |
| --- | --- |
| Instance ID | Opaque identifier for a particular world or dungeon instance |
| World epoch | Changes when the identity of the instance's world state is reset |
| Chunk coordinate | Signed integer pair in a logical two-dimensional grid |
| Tile coordinate | Integer position in the same logical grid |
| World position | Documented units on the gameplay plane |
| Unity mapping | Logical X/Y maps to Unity X/Z; visual height maps to Unity Y |
| Tile size | Declared in session/world metadata; do not assume it silently |
| Array indexing | Row-major: index = localY × width + localX |
| Surface ID | Stable numeric key into a published semantic catalog |
| Object archetype ID | Stable key describing object meaning and optional asset mapping |
| Entity ID | Scoped to an instance/epoch, with a lifetime or generation rule |
| Input sequence | Monotonic within a defined session, with documented wrap behavior |
| Server tick | Documented simulation timestamp, distinct from packet arrival time |

The world metadata can declare a tile size of one world unit for a prototype. Confirm the existing game's scale before adopting that default.

Define negative-coordinate behavior explicitly. Integer division that truncates toward zero is not sufficient for chunk lookup across the origin. With a chunk size of 32, tile X = -1 belongs to chunk X = -1 and local X = 31. Use mathematical floor division consistently across languages.

Avoid using large JSON numbers for opaque 64-bit IDs without an agreed representation; not every language preserves the same integer range. Strings are a simple portable representation for such IDs in human-readable examples.

### 3.3 Surface meaning and collision are independent

A surface catalog might define grass, dirt, stone, shallow water, and lava. These meanings should be stable even if an art update changes the texture.

Do not make “stone means blocked” a hidden client assumption. Stone can be a walkable floor or the surface beneath a wall. Likewise, water might be traversable, hazardous, or blocked depending on the game.

For a simple first contract, define separate collision flags:

| Bit | Value | Meaning |
| --- | --- | --- |
| 0 | 1 | Blocks movement |
| 1 | 2 | Blocks projectiles |
| 2 | 4 | Blocks sight |

The server remains authoritative. The flags allow a client to predict and explain the space.

If square footprints become visibly inadequate, add a documented boundary representation, such as line segments or simple convex shapes. Generate it from the same source used by the server. Do not independently smooth gameplay collision on each client.

### 3.4 A readable partial-chunk example

The following JSON illustrates message meaning. It does not commit the production protocol to JSON or define its final byte encoding.

Assume session metadata declares 32 × 32 chunks, a tile size of one world unit, surface 1 as grass, surface 2 as stone, and archetype 101 as a blocking rock.

```json
{
  "type": "terrain_patch",
  "protocolVersion": 1,
  "instanceId": "example-instance",
  "worldEpoch": 1,
  "catalogVersion": "prototype-1",
  "chunkX": -1,
  "chunkY": 2,
  "patchSequence": 1,
  "mode": "replace_region",
  "region": {
    "localX": 0,
    "localY": 0,
    "width": 2,
    "height": 2
  },
  "surfaceIds": [1, 1, 2, 2],
  "collisionFlags": [0, 0, 0, 7],
  "flatVisualHeight": 0,
  "props": [
    {
      "id": "rock-17",
      "archetypeId": 101,
      "worldX": -30.5,
      "worldY": 65.5,
      "rotationTurns": 0.25
    }
  ]
}
```

This patch discloses four cells at the beginning of the chunk. On a fresh client, the other 1,020 cells remain unknown. Missing cells are not implicitly grass, empty space, or walkable space.

The chunk begins at world position (-32, 64). The last cell in the patch occupies tile (-31, 65), whose center is (-30.5, 65.5). The rock's canonical blocking footprint is that cell in this simple example.

Define object replacement semantics alongside terrain replacement. A patch must identify which object records it replaces or removes; omission from an unrelated patch must not accidentally delete an object.

For teaching fixtures, the raw surface byte sequence would be 01 01 02 02, and the collision bytes would be 00 00 00 07. These field bytes are not a complete framed network packet.

### 3.5 Snapshot and update rules

Prefer independently understandable snapshots for newly disclosed areas. Add deltas after correctness is established.

Each delta must identify the state it applies to. If a client lacks that baseline, it should request or await an authorized snapshot rather than apply the delta to an arbitrary revision.

Distinguish a network update sequence from persistent content revision. A sequence used for an observer's stream should not unnecessarily announce every hidden change elsewhere in a dungeon.

Scope queued work to the instance, epoch, and applicable local revision. A delayed mesh build from an old instance must not become visible after a teleport.

Deleting an object, closing a door, and changing a collision boundary require explicit state updates. The client should not infer authoritative changes from animation completion.

### 3.6 Catalogs and extensibility

A catalog describes semantic IDs and, optionally, visual asset keys. A beginner should be able to implement only the semantic portion.

Define a fallback for unknown cosmetic assets: a placeholder, a generic material, or omitted decoration. Missing optional art must not remove a known obstacle from a diagnostic client.

Unknown required gameplay features need a clear compatibility response. Silently treating an unsupported hazard as harmless would create incorrect gameplay.

The protocol should negotiate supported versions and capabilities at connection time. Catalog versions and asset versions should be distinguishable from protocol versions.

Publishing possible object types can reveal what kinds of content exist. Decide whether that is acceptable as a product matter; it is different from revealing which room contains a particular object in the current instance.

## 4. Turning the tile world into a detailed environment

### 4.1 Recommended initial approach

Use a small custom chunk renderer in Unity for the initial mostly planar world. Build one ground mesh per render chunk rather than one GameObject per ground tile.

Unity supplies runtime mesh creation APIs. Its advanced mesh APIs also support construction through C# Jobs and Burst, but the simpler API is a better starting point until profiling identifies a real bottleneck. [Unity Mesh API](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Mesh.html)

Keep native Unity Terrain as an alternative for substantial outdoor heightfields. It already supports terrain layers and alphamaps, but choosing it does not remove the need for disclosure, chunk lifetime, collision agreement, and asset management. [Terrain Layers](https://docs.unity3d.com/6000.0/Documentation/Manual/class-TerrainLayer.html), [SetAlphamaps](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/TerrainData.SetAlphamaps.html)

The first visual prototype should establish which approach fits the actual camera and terrain shape. Do not build both production renderers before that decision.

### 4.2 Rendering pipeline

1. Decode authorized terrain data into the client world cache.
2. Produce a render description for the affected area.
3. Build or update ground vertices, indices, UVs, and material-control data.
4. Build walls, cliffs, shoreline pieces, or other boundaries.
5. Place authoritative objects using their disclosed transforms.
6. Add cosmetic scenery that respects the gameplay space.
7. Commit prepared rendering work within a controlled frame budget.
8. Release or pool resources when the area leaves the residency policy.

Pure calculations can be separated from Unity object mutation. Keep engine calls on supported execution paths; do not assume all Unity APIs are safe on worker threads.

### 4.3 Continuous ground

A 32 × 32 grid of quads can use 33 × 33 shared vertices and 2,048 triangles. That is an illustrative mesh layout, not a requirement that every chunk have exactly that geometry.

For flat areas, visual height can remain constant. Visual quality can improve substantially through materials and composition before introducing hills.

When adding heights, define whether samples describe cell centers or vertices. For a shared-vertex mesh, a 32 × 32-cell chunk needs a 33 × 33-vertex height grid.

Do not interpret a heightfield as support for stacked walkable floors. Bridges above tunnels, overlapping floors, and arbitrary caves require an additional topology and collision model.

### 4.4 Material blending

Surface IDs are categorical. Never smooth them by averaging the numeric IDs.

Instead, derive blend weights for the relevant surfaces. For example, a sample may contain 70% grass and 30% dirt. Normalize weights and define how they map to the shader's material channels.

Start with a small material palette per chunk or biome. Generate a modest-resolution control map on the client from disclosed terrain, or send a compact control map when its exact appearance must be authored.

Use consistent world-space texture coordinates or another explicitly aligned UV scheme so texture placement does not restart at every chunk boundary.

Material transitions alone will not remove stair-stepped silhouettes from walls and shorelines. Surface appearance and boundary geometry are separate improvements.

### 4.5 Shaped boundaries

Extract connected edges from the logical world and turn them into wall, cliff, and shoreline geometry. Options include modular edge/corner pieces, contour tracing, or a marching-squares-style contour pass.

A contour algorithm needs defined rules for ambiguous corners and narrow connections. A visually smoothed corridor must not become traversable if the authoritative collision still blocks it.

Keep the server's representation simple, but make the rendered boundary honest. Small bevels can be cosmetic. Significant changes to traversable space need corresponding gameplay geometry.

### 4.6 Scenery and composition

Use authored groups as well as individual props. A ruin corner with rubble and vegetation creates more convincing structure than unrelated objects scattered uniformly.

Placement rules should use meaning already present in the generator:

- Vegetation density can respond to biome, moisture, slope, and distance from paths.
- Rocks can cluster near cliffs or form intentional landmarks.
- Ruins can align with room anchors and road direction.
- Combat arenas can reserve open movement space and clear sightlines.
- Traversal routes can have a consistent visual language.

Epic's Electric Dreams example provides a useful reference for combining authored mesh arrangements with procedural placement rules. This plan borrows that workflow idea, not its engine-specific implementation. [Electric Dreams procedural workflow](https://dev.epicgames.com/documentation/en-us/unreal-engine/procedural-content-generation-in-electric-dreams)

Use authoritative placements for blocking or interactive objects. Cosmetic scattering can use independent per-area variation, and alternative clients may omit it entirely.

### 4.7 Borders and hidden neighbors

Adjacent chunks need consistent edge positions, normals, material transitions, and object ownership.

Choose an explicit seam strategy:

- Shared boundary samples with a defined owner.
- A small authorized border halo for calculations.
- Server-provided boundary results where exposing neighboring source data would disclose too much.

A halo is still disclosed information. Include it in the disclosure policy. Do not load an entire hidden neighboring room merely to compute a normal or blend a material.

When a neighbor is unavailable, use a stable boundary treatment and update it when legitimate data arrives. Avoid a temporary boundary that implies a walkable route.

Give cross-boundary objects a stable owner and ID so overlapping patches do not duplicate them. A large prefab that contains a hidden area must be split or otherwise treated as a larger reveal unit.

### 4.8 Asset lifetime and combat readability

Keep reusable models, textures, and shaders in the client asset pipeline. Preload assets needed for the current biome before a critical reveal where practical. Unity Addressables supports asynchronous asset loading, but gameplay disclosure remains the server's responsibility. [Unity Addressables loading](https://docs.unity3d.com/Packages/com.unity.addressables@2.7/manual/load-assets.html)

Measure decoding, object creation, GPU uploads, shader preparation, and disposal separately. An asynchronous request can still lead to costly work during completion.

For bullet hell combat, reserve contrast and visual attention for threats. Limit foliage and decorative effects that hide bullets or the character's collision footprint. Test the environment at the actual camera with a dense encounter, not only in an empty scenic view.

Let cosmetic detail degrade on slower machines while maintaining the same disclosed gameplay state and understandable collision.

## 5. Streaming and information disclosure

### 5.1 Distinguish four kinds of knowledge

| State | Meaning | Security implication |
| --- | --- | --- |
| Visible now | Currently presented under the game's visibility rules | A player or program can use it immediately |
| Prefetched | Received early for loading or timely gameplay | A modified client can inspect it before normal presentation |
| Previously disclosed | Received in the past | A modified client can retain it permanently |
| Never disclosed | Not delivered to that connection | The client cannot directly extract it from received state |

GPU residency is a separate state. An evicted mesh can still correspond to terrain whose description remains known.

Discovery and current visibility are also different. A minimap may remember explored terrain while enemy state remains hidden after an enemy leaves visibility. Preserve that distinction in data structures and messages.

### 5.2 Who authorizes a chunk

The server should derive disclosure from validated position, instance membership, gameplay visibility, and explicitly permitted transitions.

A client may request missing or stale data for an area. The server must independently check authorization before replying. Client-supplied camera positions, chunk coordinates, claimed movement speed, or “I already explored this” assertions are not sufficient.

Start with a clear policy for an open test world: a bounded area around the authoritative player position. Then refine it for dungeon boundaries, doors, parties, and special abilities.

The policy should answer both:

1. May this connection learn this terrain?
2. Does this connection currently need live updates about this entity?

Do not use a single “loaded chunk” boolean to answer both questions.

### 5.3 Storage chunks must not override disclosure

When a chunk crosses a hidden room boundary, either subdivide the disclosure region or send only allowed patches. The raw data for excluded cells must be absent from the payload.

A visibility bitmask attached to a complete hidden terrain array does not protect the array. Likewise, a whole-room prefab ID can reveal the entire known template, even if the normal camera sees only its entrance.

There is a product tradeoff here: revealing a whole room at a doorway is simpler and may be entirely acceptable. If the design requires exploration within a large room, that room cannot be the smallest disclosure unit.

### 5.4 Prefetch policy

A starting relationship for movement-driven terrain loading is:

**Required margin ≈ maximum relevant travel speed × end-to-end preparation time + safety allowance.**

End-to-end preparation time includes the server's scheduling delay, request/response timing if applicable, network delivery, decompression, decoding, mesh calculation, asset readiness, and main-thread/GPU work. Measure the complete path.

The authorized prefetch area must also cover the permitted camera footprint. A camera offset, zoom change, dash, or scripted pan can expose terrain sooner than walking speed alone predicts.

Chunk rounding adds extra disclosure. Measure the actual union of transmitted patches rather than assuming that a configured radius is the exact knowledge boundary.

Use hysteresis: keep nearby resident resources for a short period or slightly larger unload distance to avoid constant load/unload churn at a border. This manages performance; it does not increase the secrecy of previously sent information.

### 5.5 Loading states and cancellation

Client resource state can be modeled as:

```mermaid
stateDiagram-v2
    [*] --> Unknown
    Unknown --> Receiving: Authorized snapshot arrives
    Receiving --> Staged: Decode and prepare
    Staged --> Active: Commit current revision
    Active --> Staged: Authorized update
    Active --> Evicted: Residency budget
    Evicted --> Staged: Valid cached data
    Evicted --> Receiving: Snapshot required
    Receiving --> Unknown: Cancel obsolete work
    Staged --> Unknown: Instance or epoch changed
```

Here, Unknown describes the live cache entry; it does not mean a modified client has forgotten previously delivered data.

Each queued operation should carry its instance, epoch, data revision, cancellation state, and destination ownership. Before committing a result, verify that it still applies.

A door closing while its mesh is being rebuilt, or a teleport completing while old chunk work is queued, must not leave stale collision or scenery active.

### 5.6 Slow loading, doors, and teleports

Do not allow a player to walk into absent gameplay geometry as though it were empty space.

Use bounded admission rules at initial entry and authorized teleports: prepare the destination, establish a valid initial snapshot, and activate the player through the normal server transition. A loading timeout should lead to a defined failure or disconnect outcome.

A readiness acknowledgement helps coordinate presentation but is not proof of honest execution. A client must not gain indefinite invulnerability, pause an encounter, or freeze server consequences by withholding it.

During active combat, prioritize gameplay geometry and threat state. Cosmetic detail can appear later if its absence is harmless and understandable.

Doors and bends can create useful preparation time. However, prefetching layout behind a closed door explicitly discloses it. Decide whether the door is a loading aid, an exploration boundary, or both.

### 5.7 Seeds and predictability

Keep the master world seed, topology generation state, hidden encounter decisions, and reward RNG state on the server.

Clients should receive explicit results for authorized gameplay areas. They should not need a global seed to reconstruct collision or terrain.

If cosmetic scattering uses a seed, make it independent of hidden layout and encounter generation. Do not expose state from the same sequential generator that will choose future rooms or rewards.

Not transmitting a seed is insufficient if the generator's secret state is easy to infer from disclosed output. Review entropy and derivation where secrecy depends on unpredictability. Prefer independently generated cosmetic values or a reviewed keyed derivation instead of a public formula that exposes the whole world.

Publishing an algorithm is compatible with this design. The server's current hidden state and disclosure decisions provide the boundary; obscurity of the algorithm should not.

### 5.8 Information beyond terrain packets

Apply the disclosure policy to all relevant output paths, including:

- Navigation and collision structures.
- Minimap updates and discovery messages.
- Distant terrain meshes, low-detail world overviews, and instance-specific backdrops.
- Object IDs and whole-prefab references.
- Enemy spawns, health, animation state, and attachments.
- Sounds, particles, interaction prompts, damage events, and loot notifications.
- Spectator modes, reconnect responses, debugging endpoints, and administrative tools.

Some information is intentionally public, such as a world announcement or an audible threat. Document that decision. The objective is to prevent accidental disclosure, not to suppress information needed by the game.

If long-distance vistas are added, accurate distant geometry also discloses part of the layout. Choose deliberately between an allowed distant view, a coarse public representation, and nonliteral decorative scenery. The client cannot render an accurate secret landscape while remaining ignorant of that landscape.

### 5.9 Shared worlds and parties

A connection's permitted information may include knowledge shared by a party or team. Decide explicitly whether discovery, current vision, both, or neither are shared.

Even with strict per-player disclosure, players can communicate and combine their observations outside the game. Multiple legitimate accounts can gradually map a persistent instance.

Use fresh instance identity and appropriate new generation state when a dungeon is intended to provide a new exploration experience. Do not present a reused layout as protected merely because the client was asked to clear its map.

## 6. Combat, prediction, and authoritative gameplay

### 6.1 Authority is required before public multiplayer

Basic authoritative validation is a prerequisite throughout the roadmap, not a security feature postponed until the final phase.

The server owns accepted movement, obstacle interaction, cooldowns, projectile outcomes, damage, death, inventory, trade, and rewards. A client sends input or intent and receives accepted state.

Valve's guidance likewise recommends server control of game state and limiting information sent to clients as anti-cheat foundations. This is supporting rationale, not evidence that those measures eliminate bots. [Steamworks anti-cheat guidance](https://partner.steamgames.com/doc/features/anticheat)

A request such as “move east” can be validated. A message saying “my new position is beyond this wall” must not become authoritative solely because the client sent it.

### 6.2 Movement and prediction

Keep the existing movement model if it already works. Document the inputs and rules needed to reproduce a useful prediction:

- Units, speed, acceleration, and time integration.
- Collision shape and how it interacts with tiles or boundary segments.
- Server tick meaning and input sequencing.
- Accepted timing limits for queued or delayed input.
- How authoritative corrections identify acknowledged inputs.

The Unity client can predict movement locally, then reconcile with server snapshots. A beginner client may initially show server-confirmed movement with more latency and add prediction later.

Do not require bit-identical floating-point behavior across languages unless the design truly depends on it. Define tolerances and correction behavior. Quantized wire values can be useful without committing the entire simulation to fixed-point arithmetic.

If existing physics depends on a Unity-specific implementation, treat portable prediction as a separate design issue. It should not be hidden inside the terrain format.

### 6.3 Threat relevance differs from terrain relevance

A projectile outside the current terrain region may soon enter the player's reachable or visible space. A projectile fired by an undisclosed enemy can still be a relevant threat.

The relevance policy must consider the projectile's extent and motion over an appropriate delivery/interpolation horizon. A rule that only sends entities whose centers are in a currently visible cell is too restrictive for fast threats and partially visible objects.

Define treatment for offscreen projectiles, large effects, piercing attacks, beams, delayed area attacks, and attacks beginning behind an occluder.

Within the supported latency and loading envelope, a player must receive the information needed to understand and respond to an attack before its consequences appear. Conditions outside that envelope need an explicit degraded or disconnect policy, not an unlimited promise that arbitrary connections remain fair.

### 6.4 Entity entry requires a complete current state

When an entity becomes relevant, send enough state to reconstruct the present:

- Identity, lifetime/generation, type, and applicable timestamp.
- Position, velocity, and other required movement parameters.
- Current action or attack phase.
- Relevant remaining duration or projectile age.
- Current gameplay effects needed for a correct display.

Do not rely only on a historical “attack started” event that the connection never received. A late observer should not render an idle enemy while the server considers it mid-attack.

Riot's published fog-of-war work describes both latency-aware relevance and the need to restore correct ongoing effects when an entity becomes relevant. Its implementation is a useful reference for these failure modes, while the exact solution and scale must be measured for this game. [Riot's engineering article](https://www.riotgames.com/en/news/demolishing-wallhacks-valorants-fog-war)

When relevance ends, remove or freeze local presentation according to a defined rule. Stopping network updates does not erase an entity's last-known position from a modified client's memory.

### 6.5 Efficient bullet replication

Begin with an understandable authoritative projectile model. Then determine whether ordinary snapshots meet the intended workload.

For predictable trajectories, a spawn description containing origin, parameters, and authoritative start time can reduce repeated updates. Add corrections or state changes where trajectories are not predictable.

A compact pattern description is appropriate only when all of the described pattern is legitimately disclosed. Do not send a boss's complete future decision stream merely to save bandwidth.

Clients should not become responsible for deciding whether they took damage. Local projectile simulation supports presentation and prediction; the server still resolves outcomes under a documented latency policy.

Avoid withholding necessary trajectory information as a bot countermeasure. Programs can automate using valid observations, and degrading that information also damages human play.

### 6.6 Relevance computation and traffic priorities

Use spatial indexing to narrow candidate entities, then apply visibility and gameplay rules. Start with local queries and simple two-dimensional or room-based visibility appropriate to the camera.

Do not assume a full world-wide visibility table or a per-player/per-projectile raycast every simulation tick will scale. Cache suitable results, invalidate them when occluders change, and measure crowded encounters.

Terrain transfers must not monopolize the connection while combat updates wait. Define bounded message sizes, transmission budgets, fragmentation/reassembly behavior, and priorities.

Different transport channels can help, but they do not remove shared bandwidth and congestion. Test the actual transport's ordering and head-of-line behavior under map loading.

## 7. Custom clients and learning to program

### 7.1 Treat the protocol as a public interface

The public contract should be complete enough that a person using another language can understand the game without reading or linking the server's C# assemblies.

Publish:

- Message definitions and required/optional fields.
- Connection and authentication flow.
- Framing, encoding, maximum sizes, and delivery expectations.
- Coordinates, units, IDs, catalog meanings, and timing rules.
- Snapshot, delta, resynchronization, and compatibility behavior.
- Sample data and expected decoding results.
- Documented error responses and example client recovery.

Documentation should show human-readable messages even if production traffic uses a compact binary encoding.

### 7.2 Preserve a working protocol before replacing it

Audit the current packet system first. A hand-written binary protocol can be suitable if it is simple, bounded, versioned, and documented with test vectors.

Specify endianness, field widths, signedness, string encoding, array lengths, optional fields, and framing. Do not rely on compiler struct layout, runtime type names, reflection order, or a Unity serializer as the external contract.

Protobuf is an alternative if generated serializers and a shared schema would remove significant maintenance work. It supports language-neutral message definitions and implementations including C#, Python, and C++. It does not choose the transport, handle game authority, or automatically solve versioning policy. [Protocol Buffers overview](https://protobuf.dev/overview/)

Choose a single canonical application schema. If a diagnostic JSON view exists, derive it from that schema rather than maintaining a second independently evolving protocol.

### 7.3 Transport is part of the learning experience

Using the same application messages is not enough if a new client cannot connect to the transport.

If the production client uses a library-specific UDP protocol, another language needs a compatible implementation or adapter. Sending arbitrary UDP datagrams to the same port is not automatically compatible.

Before settling the teaching path, build a minimal client in a second language against the actual transport. Use that experiment to decide whether to preserve the transport as-is, provide a small SDK, or expose an additional adapter.

A broadly supported connection method can lower the entry barrier, but any additional adapter should call the same session, validation, disclosure, and simulation services. It must not become a less-restricted route to world data.

Do not introduce a separate gameplay server for each language.

### 7.4 Suggested tutorial progression

| Lesson | Learner builds | What it teaches |
| --- | --- | --- |
| 1 | Decode an offline world fixture | Arrays, IDs, coordinates, and data representation |
| 2 | Connect and complete a handshake | Networking, state, and errors |
| 3 | Draw received terrain | Rendering from a model |
| 4 | Apply partial patches | Caches, unknown data, and versioned updates |
| 5 | Send movement input | Intent versus authoritative state |
| 6 | Display other entities and projectiles | Time, interpolation, and object lifetime |
| 7 | Add movement prediction | Reconciliation and numerical behavior |
| 8 | Build a custom interface or renderer | Separation of presentation and gameplay |
| 9 | Experiment with automation where permitted | Algorithms, instrumentation, and policy |

A two-dimensional reference client is sufficient for the early lessons. Avoid requiring an asset pack, a shader compiler, or a complete terrain generator before the learner can see progress.

### 7.5 Graphics are optional; gameplay meaning is not

Custom clients may show collision outlines, replace art with simple shapes, reduce visual noise, or omit decoration. Those capabilities are inherent in an open-client design.

Decide which information is fair to disclose and let the server enforce that boundary. Do not depend on foliage, a particular camera implementation, hidden UI, or the official client's fog shader to conceal already-sent information.

If the intended competitive experience depends on visual difficulty, such as identifying a target camouflaged in scenery, support for radically different renderers creates a product conflict. Resolve it explicitly through game design or realm rules.

### 7.6 Custom clients and bots are separate policies

Supporting custom clients does not automatically permit unattended play, economy automation, or coordinated farming.

Define the policy for each realm. One possible arrangement is a main progression realm with restrictions on automation and a separate experimental realm where programming exercises and bots are welcome.

This is a proposal, not a finalized product rule. The experimental realm should have separate progression and economy if its automation would otherwise affect ordinary players.

Client openness also means that “human-only” competition cannot be guaranteed simply by requiring a particular executable. Detection and enforcement need realistic expectations and multiple sources of evidence.

### 7.7 Make experimentation safe for the actual service

Provide a local or isolated test environment, documented connection limits, and understandable server errors. Learners should be able to inspect their own inputs and the state legitimately sent to their connection.

Keep administrator access and full-world debugging separate from ordinary client capabilities. A public debugging feature must not silently reveal hidden terrain or bypass action validation.

Choose distribution terms for the protocol examples, SDK, and artwork deliberately. A minimal reference client using owned placeholder art avoids making access to the official art pack a prerequisite for learning.

## 8. Phased implementation roadmap

### 8.1 Milestones and dependencies

The order below reduces architectural uncertainty before investing heavily in art or optimization. Existing working features should be reused to shorten the relevant phases.

| Phase | Main outcome | Depends on | Completion evidence |
| --- | --- | --- | --- |
| 0 | Baseline and explicit design decisions | Existing project | Recorded architecture, constraints, and baseline |
| 1 | Portable world contract | 0 | Validated fixtures and generator adapter |
| 2 | Two clients reading one world | 1 | Unity and a second-language client agree |
| 3 | Authorized terrain streaming | 2 | Bounded disclosure and reliable chunk lifecycle |
| 4 | Continuous Unity ground | 3 | One biome rendered without visible tile seams |
| 5 | Dungeon exploration policy | 3; 4 for visual QA | Unopened areas withheld and reveal behavior correct |
| 6 | Fair streamed combat | 3 and 5 | Relevant threats and ongoing actions arrive correctly |
| 7 | Art pipeline and resource budgets | 4 and 6 | Polished encounter within measured budgets |
| 8 | Supported educational clients | 2, then stable changes from 3–6 | Tutorial and compatibility checks from a clean start |
| 9 | Persistence, observability, and scale | 5 and 6; integrate 7–8 | Recovery and workload evidence |
| 10 | Controlled release | Required preceding gates | Successful playtest, known limits, and rollback path |

Milestone A is the two-client proof at the end of Phase 2.

Milestone B is a complete playable vertical slice after Phases 3–6: streamed terrain, one improved biome, a small dungeon, and correct combat. It should be playable before the full production art pipeline exists.

Milestone C is a supported release candidate after the relevant work in Phases 7–10.

Phase durations should be estimated after Phase 0. This document does not turn an uninspected codebase, an unknown art budget, or unspecified server population into a calendar commitment.

### Phase 0 — Inspect the existing game and lock the initial boundaries

**Goal:** Determine the smallest changes that enable the architecture.

Inspect the current generator output, world ownership, packet codec, transport, simulation loop, collision logic, Unity rendering path, and shared-library target frameworks. Record working behavior before refactoring.

Confirm the intended camera, permitted zoom, movement speeds, dashes, teleports, world dimensions, expected encounter density, and deployment targets. Identify which assumptions in this document match the project and which need adjustment.

Measure a representative existing scene: frame-time distribution, server tick time, managed allocations, memory, and traffic. Preserve a repeatable test seed or explicit test fixture on the development side.

Select the first vertical slice: one outdoor area leading to a small dungeon with a door, an occluded room, a blocking obstacle, and a representative bullet pattern.

**Deliverables**

- A short architecture inventory and dependency map.
- Initial decisions for world units, camera limits, collision, and transport.
- A repeatable baseline scenario.
- A prioritized list of existing code to reuse and coupling to isolate.

**Exit gate**

The team can explain where world truth lives, how it reaches the current client, and which code changes are needed for the two-client prototype. There is no unresolved assumption that requires an engine migration.

**Defer:** Broad engine refactors, a new networking stack without evidence, and production scenery libraries.

### Phase 1 — Define the world contract and adapt the generator

**Goal:** Make the existing world understandable without Unity.

Define the minimum catalog, coordinates, surface IDs, collision fields, instance identity, patch coverage, and snapshot/version rules. Decide the canonical message encoding after inspecting the existing codec.

Write an adapter from the generator's output to the portable world representation. Keep internal generation structures private if they are not needed by clients.

Create small explicit fixtures: a flat area, a mixed-surface border, a blocked corridor, a negative-coordinate chunk, a partial room, and an updated door. Include expected positions and collision outcomes.

Provide required-versus-optional field rules. A basic decoder should not need advanced terrain blending or scenery placement to understand a wall.

Set bounded dimensions, counts, and supported values. Opaque IDs still require authorization; they are not access credentials.

**Deliverables**

- Versioned protocol/world definitions.
- Generator-to-world adapter.
- Semantic catalog.
- Human-readable fixtures and encoded test vectors.
- Coordinate, versioning, and error-handling documentation.

**Exit gate**

Fixtures decode consistently, array lengths match their declared regions, negative coordinates behave correctly, and partial patches leave unspecified cells unknown. No fixture requires a global world seed on the client.

**Defer:** Delta compression, elaborate schemas for hypothetical terrain types, and changing the generator's artistic behavior.

### Phase 2 — Prove two clients can use the same world

**Goal:** Validate the open-client architecture before graphics obscure problems.

Build a Unity debug renderer that displays simple surfaces and collision. Build a small client in a second language, preferably one suited to readable teaching examples, such as Python.

Start with the same offline fixture, then connect both clients through the real transport and session flow. A second client that only reads a JSON export does not prove network interoperability.

Use one canonical server world. Send movement intent and show authoritative position in both clients. Keep the second client deliberately simple.

Document any transport friction discovered. If an adapter is necessary, make it call the same game services and apply the same authorization as the existing path.

**Deliverables**

- Unity debug view.
- Minimal second-language reference client.
- End-to-end connection instructions.
- A demonstration of matching terrain, collision, and positions.

**Exit gate**

Both clients can join the same test instance and navigate the same blocked/open space. The second client does not import C# game assemblies, run the world generator, or depend on Unity assets.

**Defer:** Matching the official graphics, polished UI, and prediction sophistication beyond what is needed to prove the contract.

### Phase 3 — Implement authoritative terrain streaming

**Goal:** Disclose only a bounded, permitted portion of the world and manage its lifecycle correctly.

Add server-side chunk indexing and a disclosure policy based on authoritative position and instance membership. Begin with an explicitly approved open-area buffer.

Send full snapshots for newly disclosed patches. Add client cache states, revision checks, resource residency rules, and cancellation of obsolete work.

Handle movement across borders, reconnects, legitimate teleport preparation, delayed delivery, duplicate messages, and snapshot resynchronization.

Place bounds on client requests, queued work, packet sizes, decompression, and retained resources. Unauthorized requests should not reveal hidden object counts or confirm the existence of private areas through unnecessary details.

Introduce basic network conditions and collect chunk preparation timings. Separate combat traffic from large terrain work through the actual transport's supported mechanisms.

**Deliverables**

- Server terrain streamer and disclosure checks.
- Client chunk cache and loading state machine.
- Initial prefetch/residency configuration.
- Per-connection transmitted-terrain debug view.

**Exit gate**

Joining does not send the whole world. Fabricated distant requests and foreign-instance requests do not obtain terrain. Borders and reconnects do not leave holes or mix instance data. A client that draws everything it receives sees only the explicitly permitted buffer.

**Defer:** Complex room-specific occlusion, highly optimized delta formats, and invisible streaming under every conceivable connection condition.

### Phase 4 — Replace the debug ground with continuous Unity surfaces

**Goal:** Demonstrate a clear visual improvement using the same world messages.

Build chunk meshes with consistent coordinates and borders. Add a small material palette and smooth control weights derived from disclosed surfaces.

Introduce one boundary system, such as modular cliff edges or contour-based walls, and a few authored scenery groups. Keep gameplay footprints unchanged unless the authoritative contract is deliberately extended.

Add flat-height support first; introduce a small height variation example only if it benefits the target camera. Compare the custom mesh approach with native Terrain only if the representative scene needs its capabilities.

Evaluate the scene while moving and during combat. Inspect surfaces at adjacent chunk edges, corners, and newly disclosed patches.

**Deliverables**

- Runtime chunk mesh builder.
- Surface-to-material mapping and blend-control generation.
- First shaped boundary renderer.
- One visually improved biome with a small coherent asset set.

**Exit gate**

The world appears continuous at the intended camera. Textures and geometry align across chunk boundaries. The simple client still renders the same gameplay world from unchanged required fields.

**Defer:** Many biomes, extensive heightfield features, expensive foliage systems, and Jobs/Burst conversion without measurements.

### Phase 5 — Implement dungeon disclosure and exploration

**Goal:** Make unexplored-layout protection a measurable server property.

Define room/patch reveal rules, door behavior, discovery memory, current visibility, and party sharing.

Add partial disclosure where transport chunks cross a secrecy boundary. Ensure border samples, prefab references, minimaps, collision, and navigation output follow the same policy.

Keep generation secrets server-side and separate cosmetic variation from hidden decisions. Review whether disclosed templates or repeated layouts make a particular secret predictable despite packet filtering.

Build the official fog presentation from the authorized/discovered state. Treat that effect as presentation, not as the mechanism that protects data.

Test moving toward an unopened room, retreating, returning, observing a teammate's reveal, changing doors, and starting a new instance.

**Deliverables**

- Written reveal policy.
- Room/patch authorization and discovery state.
- Fog/minimap presentation.
- Disclosure regression scenarios covering indirect output paths.

**Exit gate**

The intended hidden room's layout is absent from the client's received data before authorization, including supporting data structures. Opening the room results in a valid current snapshot. A new instance cannot reuse old-instance patches accidentally.

**Defer:** An unnecessarily general three-dimensional visibility engine and attempts to make previously disclosed terrain secret again.

### Phase 6 — Integrate combat relevance and prediction

**Goal:** Make the streamed world play correctly under realistic network conditions.

Document the simulation clock, input acceptance rules, prediction/reconciliation behavior, and latency policy for hits.

Separate terrain disclosure from live-entity relevance. Include threat extents and delivery time when deciding whether a projectile, beam, or area attack needs to reach a player.

Implement complete entity entry snapshots and correct lifetime handling. Ongoing effects should resume at their present state when newly relevant.

Exercise a representative dense encounter during chunk loading, doorway reveals, movement corrections, and disconnections. Measure relevance cost and traffic before choosing pattern compression or more aggressive culling.

Add a controlled handling path for clients that cannot remain within the supported loading/latency envelope.

**Deliverables**

- Input and timing contract.
- Relevant-entity snapshots and updates.
- Projectile/threat relevance rules.
- Prediction support for the official client and readable reference behavior.
- Combat traces under representative network conditions.

**Exit gate**

Normal supported conditions do not produce hidden-projectile hits caused by overly narrow disclosure, stale attack poses, or delayed chunk work. Clients cannot claim their own damage immunity or use readiness messages to pause authoritative combat.

**Defer:** Exhaustive optimization and perfectly deterministic cross-language simulation unless measurements show they are required.

### Phase 7 — Develop the art pipeline and meet resource budgets

**Goal:** Turn the visual prototype into a repeatable production workflow.

Build a small biome kit and authoring rules for surfaces, boundaries, landmarks, arena composition, and cosmetic scenery.

Separate reusable asset packages from instance layout. Add reference-counted asset lifetime, object pooling where useful, and controlled build/commit queues.

Profile expensive work. Adopt Jobs/Burst, batching, instancing, lower-detail meshes, or reduced cosmetic density only to address identified costs. Avoid changing every rendering technique at once.

Validate border ownership and asset version compatibility. An unload from one chunk must not dispose of a shared asset still used by another.

Create quality settings that reduce cosmetic cost without changing authoritative collision or required threat information.

**Deliverables**

- Authoring guidance and first production-quality biome kit.
- Asset manifest and cache strategy.
- Measured streaming and rendering budgets.
- Quality settings and approved fallback behavior.

**Exit gate**

A polished representative encounter stays within the chosen frame and memory budgets on target hardware. Loading and unloading do not produce unbounded growth, recurring spikes, duplicated props, or misleading geometry.

**Defer:** A large content expansion until the pipeline has demonstrated repeatable quality and predictable cost.

### Phase 8 — Publish a supported client-development experience

**Goal:** Make the second-client prototype understandable and maintainable for other people.

Turn the protocol notes into a versioned specification. Clean up the reference client, provide fixtures, and write the tutorial progression from offline decoding through networked play.

Keep a clean-start compatibility check so the guide is not dependent on undocumented local configuration.

Document what a custom client may assume, what the server guarantees, and which optional capabilities it may omit.

Finalize the policy for custom clients and automation. If an experimental realm is offered, isolate its progression and expose only the intended debugging capabilities.

If third-party clients should use official artwork, define a separate portable asset distribution approach and applicable permissions. Do not make this a prerequisite for the simple reference client.

**Deliverables**

- Protocol specification and catalog documentation.
- Minimal reference client and optional SDK.
- Tutorial materials and sample traffic.
- Version compatibility policy.
- Custom-client and automation rules.

**Exit gate**

A developer unfamiliar with the server internals can connect a clean reference client, receive terrain, move, and display an encounter using the published materials. Alternate transports, if offered, enforce the same game rules.

**Defer:** A marketplace, arbitrary executable plugins, and support for every programming language.

### Phase 9 — Add durable state, observability, and scale evidence

**Goal:** Operate the system beyond a local prototype.

Implement instance metadata, generator-version retention, durable gameplay changes, discovery persistence where intended, and explicit reconnect behavior.

Add per-instance and per-connection metrics for chunk requests, authorization decisions, preparation times, traffic, entity relevance, errors, and queue pressure.

Run representative population and projectile workloads, including many players crossing boundaries together. Compare results to the baseline and chosen budgets.

Exercise server restart, client disconnect, asset failure, version mismatch, and stale cached state. Validate administrative/debug access separately from ordinary sessions.

Introduce behavioral evidence collection for abuse investigations without treating a single route, reaction time, or performance statistic as conclusive proof of automation.

**Deliverables**

- Persistence and recovery implementation.
- Operational dashboards and diagnostic traces.
- Load-test scenarios and observed capacity limits.
- Version/deployment compatibility and rollback procedures.

**Exit gate**

The chosen supported workload has measured capacity evidence. Restart/reconnect paths preserve intended state and authorization. Queue pressure and malformed input have bounded outcomes. Debug tooling does not grant ordinary clients a full-world view.

**Defer:** Claims of unlimited scale and automatic punishment based on weak heuristics.

### Phase 10 — Run a controlled playtest and prepare release

**Goal:** Confirm the architecture supports the actual game and the learning experience.

Run a limited playtest of the complete vertical slice using the official client, the reference client, and approved experimental clients.

Collect feedback on combat readability, loading, exploration, controls, corrections, and tutorial difficulty. Investigate cases where the simple client has an advantage the game design did not intend.

Check supportability: useful error messages, reconnect behavior, compatibility guidance, known limits, and a way to roll back a problematic build.

Release content and protocol changes together only when their compatibility relationship is understood. A visually impressive screenshot is not a substitute for a successful moving, fighting, reconnecting session.

**Deliverables**

- Playtest findings and resolved priority defects.
- Supported configuration and compatibility notes.
- Updated performance/disclosure evidence.
- A release candidate with a concrete rollback path.

**Exit gate**

The game is enjoyable and technically stable within its declared operating envelope, exploration behavior matches the documented policy, and the public client-development path works from a clean start.

**Defer:** Expanding the world or adding more systems merely to postpone resolving problems in the core encounter.

## 9. Performance and bandwidth planning

### 9.1 An illustrative terrain payload

The following arithmetic describes one fully authorized 32 × 32-cell chunk. It is not a measured packet size or a finalized encoding.

| Field | Assumption | Raw size |
| --- | --- | --- |
| Surface IDs | 32 × 32 × 1 byte | 1,024 bytes |
| Collision flags | 32 × 32 × 1 byte | 1,024 bytes |
| Optional vertex heights | 33 × 33 × 2 bytes | 2,178 bytes |
| Subtotal with heights | Sum of the three fields | 4,226 bytes, approximately 4.13 KiB |
| Optional four-channel blend map | 64 × 64 × 4 × 1 byte | 16,384 bytes, or 16 KiB |
| Subtotal including that blend map | 4,226 + 16,384 | 20,610 bytes, approximately 20.13 KiB |

One-byte surface IDs assume the relevant catalog or palette fits. A larger ID space changes the calculation. Height samples need a declared scale and offset; consistent quantization across shared borders is necessary to avoid seams.

These values exclude headers, object placements, coverage metadata, compression, framing, acknowledgements, and retransmission. JSON examples occupy a different number of bytes.

The blend map can often be generated locally. Full-resolution photographic textures and models are separate asset downloads.

For a partially authorized chunk, send only the allowed data and any explicitly permitted boundary information. The table does not justify transmitting hidden cells to preserve a convenient fixed payload.

### 9.2 Network size is not memory size

A compact wire representation may expand during decoding. Arrays, object overhead, temporary buffers, floating-point control maps, meshes, collider data, and GPU resources all consume additional memory.

Track at least:

- Serialized and compressed bytes.
- Client cached world data.
- Work waiting in decode/build queues.
- Live meshes and instance data.
- Shared textures/materials and other asset residency.
- Temporary allocations and garbage-collection pressure.

Bound both queue length and total queued bytes. A small per-chunk cost can still become a large spike when many chunks arrive together.

### 9.3 Measure the supported operating envelope

At a 60 FPS target, the entire frame has approximately 16.67 ms. Streaming work receives only a portion of that budget. A 60 Hz server would independently have approximately 16.67 ms per simulation tick; the two budgets are not interchangeable.

Choose targets after baseline measurement. Record frame and tick distributions, especially upper percentiles, rather than relying only on averages.

Use representative scenarios with:

- Normal traversal and the fastest allowed movement.
- A cold asset cache and an already-warm cache.
- A door opening into an active encounter.
- A legitimate teleport.
- Many players entering an area together.
- A dense projectile pattern while new ground is loading.
- Leaving, returning, disconnecting, and reconnecting.

As an initial network test set, 50 ms, 150 ms, and 250 ms RTT scenarios can be combined with selected jitter, loss, and bandwidth limits. Treat these as proposed experiments; decide the actual supported range from the intended audience and combat behavior.

Test at least one burst of loss or stall, not only steady random loss. Long terrain transfers and combat traffic may interact differently under burst conditions.

### 9.4 Core metrics

| Area | Metric | Decision it supports |
| --- | --- | --- |
| Disclosure | Bytes and regions sent per connection | Whether the policy reveals more than intended |
| Terrain readiness | Time from local request/receipt stages to usable geometry | Prefetch and admission settings |
| Queues | Queued bytes, age, cancellations, stale commits rejected | Backpressure and lifetime correctness |
| Client performance | Frame-time percentiles, allocations, GPU cost, resident memory | Rendering and resource decisions |
| Server performance | Tick-time percentiles and relevance cost | Supported population and encounter complexity |
| Network | Terrain versus combat traffic, retransmission, backlog | Priorities and bandwidth budgets |
| Combat | Late relevance entries, corrections, stale action states | Fairness and reconstruction rules |
| Compatibility | Decode errors and snapshot resynchronizations | Protocol quality and upgrade behavior |
| Operations | Reconnect failures and recovery duration | Service reliability |

Use compatible timestamps for measurements. Do not subtract unsynchronized server and client clocks and call the result one-way latency. Local monotonic timing, RTT observations, and a documented clock model provide a safer basis.

### 9.5 Optimize in an order that preserves understanding

First remove unnecessary disclosure and repeated work. Then address allocation and asset-lifetime problems. Next optimize expensive mesh preparation or object submission. Finally consider more complex compression and replication strategies.

Retain a readable diagnostic representation and fixtures even if the wire format becomes highly compact. Optimization should not make the only explanation of a packet be a large C# implementation.

## 10. Validation and development tools

### 10.1 Tests that protect architectural promises

The most valuable tests validate invariants and cross-system behavior. Avoid building a large suite that merely repeats internal implementation details.

| Test group | Representative cases | Required result |
| --- | --- | --- |
| Coordinates | Negative tiles, chunk edges, corners, unit scale | All clients agree on positions and ownership |
| Protocol | Valid fixtures, truncated frames, invalid lengths, unknown required features | Correct decoding or bounded, documented rejection |
| Patch merging | Partial coverage, duplicates, stale baselines, missing deltas | Unknown areas remain unknown; state converges correctly |
| Instance lifetime | Teleport with work in flight, reconnect, old cached data | No cross-instance or stale-epoch activation |
| Seams | Four-chunk corner, missing neighbor, mixed materials, height borders | No cracks or misleading collision |
| Disclosure | Closed room, secret prefab, collision export, minimap, debug output | Only policy-authorized information reaches the connection |
| Movement | Wall corners, diagonal contact, fast movement, correction | Server authority and understandable prediction |
| Entity entry | Mid-attack reveal, aged projectile, reused entity ID | Correct current state and lifetime |
| Combat timing | Doorway threats, offscreen approach, network delay during loading | Fair behavior within the supported envelope |
| Resource lifetime | Repeated traversal, cancelled builds, shared asset unload | Bounded memory and valid references |
| Recovery | Server restart, version mismatch, failed asset download | Defined recovery or clear failure |
| Interoperability | Official and reference client using the same fixtures/server | Equivalent gameplay interpretation |

Test decompressed-size limits as well as packet-size limits. A small compressed input can otherwise cause disproportionate allocation.

For the encoded protocol, keep golden test vectors and a small compatibility check in each supported reference implementation. Add targeted malformed-input testing where parsers allocate or index from network-controlled values.

### 10.2 A client that draws everything received

Maintain a development mode that displays every terrain cell, entity, and supporting object received by an ordinary connection, regardless of the official fog or camera presentation.

This answers the useful security question: “What does this connection actually know?”

Compare its recorded data to the explicit disclosure policy. Prefetched terrain may legitimately be visible in this mode. The test should not confuse a deliberately permitted buffer with a defect.

The tool should use ordinary client permissions. A separate administrator's full-world view is useful for diagnosis, but it is not evidence of what a normal connection receives.

### 10.3 Development overlays

Provide focused overlays for:

- Storage and render chunk boundaries.
- Authorized patches, known terrain, and current visibility.
- Queue age, current revision, and instance/epoch.
- Authoritative versus predicted collision/position.
- Entity relevance reasons and incoming threat extents.
- Asset residency and scene-construction cost.

These are development features. Ordinary product flows should explain gameplay or actionable loading failures rather than expose internal subsystem details.

### 10.4 A representative end-to-end acceptance scenario

1. Start a new dungeon instance whose hidden layout is available only to the server.
2. Join with the official Unity client and the simple reference client.
3. Confirm that both receive the same allowed starting terrain and gameplay state.
4. Walk to a chunk border and observe seamless preparation.
5. Approach a closed room and inspect the ordinary connection's recorded output.
6. Confirm that the room's withheld data is absent, including auxiliary representations.
7. Open the room and reconstruct its current terrain and active encounter.
8. Fight a representative pattern under the supported network profiles.
9. Leave the room and return; discovery is preserved according to policy.
10. Disconnect and reconnect; receive valid current state without stale actions.
11. Enter a new instance and verify that old data cannot populate it.
12. Repeat enough traversal to demonstrate bounded residency and queue behavior.

This scenario connects the major promises of the project: useful exploration, attractive presentation, correct combat, and interoperable clients.

## 11. Persistence and operations

### 11.1 What to persist

Keep instance identity, world epoch, relevant generation/content versions, durable world changes, and the player/party discovery state required by the design.

The baseline world may be persisted explicitly or reconstructed from retained generation inputs and an exact supported generator version. A seed alone is not enough if generation code, dependencies, ordering, or nondeterministic behavior can change the result.

Persist mutable gameplay facts independently from cosmetic choices: opened doors, removed blocking objects, encounter outcomes, and any durable resource state.

### 11.2 Cache identity and reconnects

Client caches must distinguish instances, epochs, catalogs, and applicable terrain revisions. A matching coordinate is not a sufficient cache key.

On reconnect, the server reestablishes session membership and current authorization. It sends whatever current snapshots are needed; it does not trust a client's claimed discovery or local revision as proof of access.

If the product permits previously discovered terrain to be redownloaded, authorize it using the server's discovery record or another deliberate policy.

A retained old map can remain known to a modified client. Persistence rules should describe what the service resends, not claim to erase that knowledge.

### 11.3 World and asset updates

Version the meaning of world data separately from visual asset updates.

An art refresh can often preserve semantic IDs. A collision or gameplay change needs an authoritative update and appropriate compatibility handling.

Retain enough old content or migration information for active instances to behave consistently during deployment. Do not regenerate a live dungeon under new rules without deciding what happens to its players and persistent changes.

### 11.4 Operational failure behavior

Define responses to unsupported versions, repeated invalid requests, failed terrain preparation, sustained congestion, asset errors, and server restart.

Use bounded retries. A malicious or broken client must not force unlimited snapshot generation, repeated large allocations, or expensive regeneration of unauthorized areas.

Operational logs should support diagnosis while keeping administrator-only world state and generation secrets out of ordinary client-facing output.

### 11.5 Abuse evidence and enforcement

Collect information useful for investigating impossible actions, repeated invalid commands, suspicious automation patterns, and economy abuse.

Do not equate an efficient route, a low reaction time, or long play duration with proof of cheating. Custom clients and skilled players make simplistic assumptions particularly unreliable.

Keep investigation, evidence, and enforcement policy distinct from authoritative rejection of an impossible action. Rejecting movement through a wall is an immediate rule check; deciding whether valid inputs came from prohibited automation is a different problem.

## 12. Risks and decisions to resolve

### 12.1 Main risks

| Risk | Consequence | Planned response |
| --- | --- | --- |
| Layout accidentally ships inside an asset or prefab | Hidden areas can be inferred before exploration | Separate reusable pieces from instance assembly; review reveal units |
| Cosmetic smoothing changes apparent collision | Unfair movement or projectile behavior | Shared canonical boundaries and visual/collision overlays |
| Prefetch reveals too much | Exploration becomes weaker than intended | Measure transmitted coverage and choose room/patch rules deliberately |
| Relevance is too restrictive | Late enemies or invisible threats | Conservative threat margins and complete entry snapshots |
| Terrain queues block combat | Stutters, delayed state, corrections | Budgets, cancellation, traffic priorities, and workload tests |
| Shared assets are disposed too early | Missing scenery or rendering faults | Explicit ownership and reference-counted lifetime |
| C# assumptions leak into the protocol | Other-language clients become difficult | Independent reference implementation and documented encoding |
| Predictable seeds expose hidden generation | New layouts can be reconstructed | Keep generation state server-side and review independent variation |
| Old data is accepted after a transition | Wrong terrain or entity state appears | Instance/epoch/revision checks at receive and commit |
| Custom rendering changes intended difficulty | Competitive imbalance | Base fairness on disclosed gameplay and explicit realm design |
| Persistent maps are treated as permanently secret | Security promise fails after exploration | Accept accumulated knowledge; use fresh instances where appropriate |
| Scope expands before a playable slice | Development stalls in infrastructure | Enforce milestone gates and defer advanced systems |

### 12.2 Decisions to make at the appropriate phase

| Question | Initial direction | Resolve by |
| --- | --- | --- |
| How far can the camera zoom or move? | Start with a defined, limited gameplay footprint | Phase 0 |
| Is height cosmetic or part of movement? | Preserve current planar gameplay initially | Phase 0–1 |
| Does the existing codec serve other languages well? | Preserve it if the reference client proves it practical | Phase 2 |
| Are rooms revealed all at once? | Use explicit room/patch rules; prefer simplicity where gameplay allows | Phase 5 |
| Is exploration shared with a party? | Make discovery and live vision separate choices | Phase 5 |
| Which network conditions are supported for combat? | Decide from measured playability | Phase 6 |
| Must custom clients display official artwork? | No for the learning path; make detailed art optional | Phase 8 |
| Where is automation permitted? | Consider an isolated experimental realm | Phase 8 |
| What survives a dungeon restart or regeneration? | Preserve only deliberately durable state | Phase 9 |
| What population and projectile load define capacity? | Use product targets and measurements, not engine claims | Phase 9 |

### 12.3 Avoid premature commitments

Do not select an engine migration, rewrite all C# libraries, adopt a new serializer, replace the transport, or implement a complex terrain stack solely because a larger game uses it.

Unreal's World Partition is a useful example of spatial asset streaming, but that facility is not a substitute for this game's per-connection disclosure policy. [World Partition documentation](https://dev.epicgames.com/documentation/en-us/unreal-engine/world-partition-in-unreal-engine)

Choose technology in response to measured problems in the representative slice. Preserve the ability to explain the system through small messages, explicit state, and a simple reference client.

## 13. First implementation backlog and handoff

### 13.1 Initial tickets

These are small starting assignments to refine after inspecting the repository. They are not instructions to implement the entire roadmap in one pass.

| Order | Ticket | Concrete completion condition |
| --- | --- | --- |
| 1 | Inventory world, transport, collision, and rendering code | Existing ownership and coupling are recorded |
| 2 | Capture a representative baseline | Repeatable scene and measurements exist |
| 3 | Document coordinates and world units | Negative-coordinate and border examples agree |
| 4 | Define semantic surfaces and collision flags | No gameplay meaning depends on a Unity material |
| 5 | Define snapshot/patch identity and coverage | Partial unknown terrain has explicit semantics |
| 6 | Adapt generator output | Existing generation produces portable data |
| 7 | Create tiny explicit fixtures | Expected terrain and collision can be inspected by hand |
| 8 | Define bounded encoding and test vectors | Decoder behavior is documented and checked |
| 9 | Add a Unity debug view | It displays terrain, unknown cells, and collision |
| 10 | Build a second-language decoder and viewer | It agrees with the Unity fixture view |
| 11 | Connect the reference client to the real server | Session and transport interoperability work |
| 12 | Move through the shared test world | Both clients obey authoritative collision |
| 13 | Add per-connection terrain authorization | Distant and foreign-instance requests are rejected |
| 14 | Add chunk lifetime and stale-work cancellation | Borders and transitions do not activate obsolete data |
| 15 | Build one continuous ground material prototype | Better presentation uses the same gameplay contract |

### 13.2 Suggested first playable slice

Use a small generated outdoor area, a path, one clear landmark, a dungeon entrance, a short corridor, a closed room, and one encounter.

Include enough variety to exercise the system: a grass/stone transition, a chunk corner, an object crossing a render boundary, an occluding wall, a dynamic door, and a projectile that approaches from outside the immediate view.

Avoid measuring only a carefully staged empty room. The first slice should expose the actual interactions between art, loading, exploration, and combat.

### 13.3 Instructions for resuming implementation later

1. Read this plan and the repository's current instructions.
2. Inspect the actual code and update assumptions before editing.
3. Preserve existing working behavior and reusable C# libraries.
4. Pick the earliest incomplete phase and a small testable slice within it.
5. Keep required world data independent of Unity.
6. Keep all disclosure and authoritative gameplay decisions on the server.
7. Maintain the simple reference client as the architecture evolves.
8. Record measured outcomes and update the plan when a decision changes.

At handoff, record the last completed gate, relevant code locations, protocol/catalog versions, fixtures used, observed performance, known defects, and the next small implementation step.

## 14. Glossary

| Term | Meaning in this plan |
| --- | --- |
| Authoritative server | The system that decides accepted gameplay state |
| Semantic surface | A surface's game meaning, such as grass or stone |
| Storage chunk | A unit for indexing, loading, or persisting world data |
| Render chunk | A unit of client geometry and rendering lifetime |
| Disclosure region | The area the server is allowed to reveal together |
| Terrain patch | A message describing an explicitly covered part of a chunk |
| Coverage | Which cells a patch actually describes |
| Prefetch | Receiving data before normal presentation so it can be prepared |
| Residency | Whether a resource is currently held in CPU/GPU memory |
| Discovery | Terrain knowledge accumulated according to gameplay rules |
| Current visibility | What the player is presently entitled to observe |
| Interest management | Selecting which world/entities are relevant to a connection |
| Alphamap or blend map | Weights controlling how surface materials are mixed |
| Border halo | Extra neighboring samples used to calculate a boundary |
| Prediction | A client's provisional simulation for responsiveness |
| Reconciliation | Correcting prediction using authoritative results |
| Snapshot | Sufficient current state to establish a valid local baseline |
| Delta | An update that depends on a specified earlier baseline |
| World epoch | A generation marker preventing reuse of obsolete instance state |
| Head-of-line blocking | Later data waiting behind earlier incomplete delivery |
| Reference client | A small implementation showing how to use the public protocol |
| Golden test vector | Fixed input bytes/data with documented expected interpretation |

## 15. Technical references

These primary sources were consulted during the discussion. The phase order, component design, example payloads, calculations, and proposed gates are recommendations for this project, not claims that another game uses this exact architecture.

Verify API/package compatibility against the actual project version when implementation resumes.

1. [Unity Mesh API](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Mesh.html) — Runtime mesh creation and the simple/advanced C# API paths.
2. [Unity Terrain Layers](https://docs.unity3d.com/6000.0/Documentation/Manual/class-TerrainLayer.html) — Reusable surface assets and terrain texturing.
3. [Unity TerrainData.SetAlphamaps](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/TerrainData.SetAlphamaps.html) — Assigning terrain texture blend weights through code.
4. [Unity Addressables asset loading](https://docs.unity3d.com/Packages/com.unity.addressables@2.7/manual/load-assets.html) — Asynchronous loading of reusable client assets.
5. [Epic's Electric Dreams procedural workflow](https://dev.epicgames.com/documentation/en-us/unreal-engine/procedural-content-generation-in-electric-dreams) — Combining authored content with procedural placement.
6. [Unreal World Partition](https://dev.epicgames.com/documentation/en-us/unreal-engine/world-partition-in-unreal-engine) — Spatial cell streaming as an engine resource-management concept.
7. [Riot's VALORANT fog-of-war engineering](https://www.riotgames.com/en/news/demolishing-wallhacks-valorants-fog-war) — Network relevance, advance delivery, and restoring ongoing state.
8. [Steamworks anti-cheat guidance](https://partner.steamgames.com/doc/features/anticheat) — Server authority and limiting unnecessary state disclosure.
9. [Protocol Buffers overview](https://protobuf.dev/overview/) — A possible language-neutral schema and serialization option.
