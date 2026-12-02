# World generator catalogue

The generator embeds the built-in files. The file name without `.yaml` is the
stable obstacle ID and uses lowercase letters, digits, and single hyphens. Keep
published IDs when adding variants or changing artwork.

Obstacle files describe a circle radius or rectangle width and depth in world
units. They also specify collision (`solid`, `low`, `concealment`, `hazard`, or
`cosmetic`), height (`ground`, `low`, or `tall`), a list of tags, a positive variant
count, and a rotation rule (`fixed`, `quarter-turns`, or `free`).

See [oak.yaml](obstacles/oak.yaml) for an example.

Scatter files select biomes and can also filter by `regionTheme` and `danger`.
Each archetype layer lists positive weights, spacing in world units, and a
patch wavelength and coverage. Optional `slope`, `moisture`, `distanceToWater`,
and `distanceToRoad` ranges accept `min` and `max` bounds. Slope is measured per
world unit. Moisture, danger, and coverage range from zero to one. A structure
layer specifies a structure ID and the density per 10,000 square world units.

An archetype layer samples one jittered candidate per world-space cell. Each
cell uses the world seed, rule ID, layer, and coordinates to choose its position,
archetype, scale, variant, and rotation. Patch noise and local terrain then
determine whether that candidate is eligible for placement.

The obstacle pass places the largest footprints first. A footprint keeps at
least two world units from protected clearance around routes, landmarks,
landings, sites, and spawn points. Its occupied tiles keep at least three world
units from water, the map edge, and other blockers. The minimum increases to
twice the larger of the configured player radius and one world unit, plus two
tiles, whenever that requires more space. The wadeable-stone rule can place a
solid footprint on stream and shallow-water tiles with positive traversal speed.
Those placements keep the same spacing from blocked water and pass a local
connectivity check before acceptance.

Sight blockers keep 12 world units clear around landings and court entrances.
The pass rejects corner-only contacts. Blocking footprints can cover up to
0.5% of safe land, then 1%, 2%, 2.5%, 3.5%, and 5% in the higher danger tiers.

Files in `structures/` use equal-width rows of `#` for blockers and `.` for
open cells. `cellSize` sets each cell's world-unit size. A structure rotates in
quarter turns and places as one object before scatter. A local traversal check
rejects any template placement that encloses space an actor could still occupy.

The first catalogue pairs `mossy-boulder`, `driftwood-rocks`,
`meridian-monolith`, `ruined-archway`, and `roadside-milestone` with the game's
existing `MossyBoulders`, `DriftwoodRocks`, `MeridianMonolith`, `RuinedArchway`,
and `RoadsideMilestone` props. Roadside placements stay beside protected roads.

Gameplay layout 11 expands the solid catalogue by biome group.

| Biomes | Archetypes |
| --- | --- |
| Grassland, savanna, shrubland | Thorn acacia, termite mound |
| Marsh, stream, shallow water | Marsh deadwood, standing stone |
| Desert, badlands | Sandstone hoodoo, badland spire |
| Tundra, alpine meadow, rocky mountain | Scree boulder, dead pine |
| Snow peak, glacier | Ice shard, serac |
| Ash waste, volcanic, blightlands | Basalt column, charred trunk, blight growth |

## Fixed-outworld obstacle pilot

Seed 1337 was pinned in two local manifests under
`artifacts/obstacle-pilot/` in the generator checkout. The pilot used a
1,024 × 640-unit continent, the `alpha` spawn profile and the game's 0.35-unit
player radius. Both archives were loaded by the game as fixed outworlds.

| Units per tile | Placed objects | Objects per 74.7 × 42-unit camera area | Playable tiles blocked by placed objects | Clear game route steps |
| ---: | ---: | ---: | ---: | ---: |
| 2.0 | 155 | 1.97 | 0.62% | 935/935 |
| 0.5 | 377 | 5.11 | 0.42% | 5,524/5,524 |

A loopback client walked the opening approach and moved around an imported
blocker in both worlds. The direct movement, projectile ray and sight line hit cover. These
checks settle the first catalogue at the measured spacing and patch coverage.

| Scatter layer | Spacing in world units | Patch coverage |
| --- | ---: | ---: |
| Temperate forest | 4.5 | 0.58 |
| Shore rocks | 5.5 | 0.62 |
| Roadside ruins | 14 | 0.55 |

See [temperate-forest.yaml](scatter/temperate-forest.yaml) for both layer types.
