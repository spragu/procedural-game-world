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
tiles, whenever that requires more space.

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

See [temperate-forest.yaml](scatter/temperate-forest.yaml) for both layer types.
