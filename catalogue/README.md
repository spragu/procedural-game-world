# World generator catalogue

The generator embeds the built-in files. The file name without `.yaml` is the
stable obstacle ID and uses lowercase letters, digits, and single hyphens. Keep
published IDs when adding variants or changing artwork.

Obstacle files describe a circle radius or rectangle width and depth in world
units. They also specify collision (`solid`, `low`, `concealment`, `hazard`, or
`cosmetic`), height (`ground`, `low`, or `tall`), a list of tags, a positive variant
count, and a rotation rule (`fixed`, `quarter-turns`, or `free`).

See [oak.yaml](obstacles/oak.yaml) for an example.
