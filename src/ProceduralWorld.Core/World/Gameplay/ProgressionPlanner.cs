namespace ProceduralWorld.Core.World.Gameplay;

internal static class ProgressionPlanner
{
    public static WorldLandmark[] Plan(
        TraversalMap traversal, WorldRoute primary, WorldLandmark endgame, CancellationToken cancellationToken,
        IReadOnlyList<WorldCrossing>? crossings = null)
    {
        var profile = traversal.Profile;
        var terrain = traversal.Terrain;
        float tileSize = traversal.Scale.TileSize;
        var distances = new float[primary.Tiles.Count];
        for (int index = 1; index < distances.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            distances[index] = distances[index - 1] + Distance(primary.Tiles[index - 1], primary.Tiles[index]);
        }

        float totalDistance = distances[^1];
        if (totalDistance <= 0f) throw new GameplayGenerationException("A progression route must connect different locations.");
        TilePosition entry = primary.Tiles[0];
        float startDanger = Math.Min(terrain[entry.X, entry.Y].Danger, profile.MaximumStarterDanger);
        float endDanger = terrain[endgame.Center.X, endgame.Center.Y].Danger;
        var landmarks = new List<WorldLandmark>();
        for (int pairAttempt = 0; pairAttempt < 3; pairAttempt++)
        {
            landmarks.Clear();
            float footprintScale = 1f - pairAttempt * 0.25f;
            if (!AddMilestone(ProgressionStage.Frontier, LandmarkPattern.Gatehouse, "Wayfarer Gate", 0.28f, 0.15f, 0.43f, profile.ArenaRadius * 0.5f * footprintScale)) continue;
            if (AddMilestone(ProgressionStage.Heartland, LandmarkPattern.Terraces, "Resonance Terraces", 0.62f, 0.48f, 0.8f, profile.ArenaRadius * 0.65f * footprintScale)) break;
        }
        if (landmarks.Count != 2)
            throw new GameplayGenerationException("No separated frontier and heartland landmarks fit along the interior approach. Try another seed or a smaller physical extent.");
        if (profile.ContentDensity is { } density)
        {
            double worldArea = (double)traversal.Scale.Width * traversal.Scale.Height;
            int totalLandmarks = GameplayContentDensity.Count(worldArea, density.AreaPerLandmark, 3, 8);
            for (int index = 0; index < totalLandmarks - 3; index++)
            {
                float target = (index + 1f) / (totalLandmarks - 2);
                var stage = target < .5f ? ProgressionStage.Frontier : ProgressionStage.Heartland;
                var pattern = stage == ProgressionStage.Frontier ? LandmarkPattern.Gatehouse : LandmarkPattern.Terraces;
                string name = stage == ProgressionStage.Frontier ? $"Frontier Outpost {index + 1}" : $"Heartland Court {index + 1}";
                AddMilestone(stage, pattern, name, target, Math.Max(.06f, target - .12f), Math.Min(.94f, target + .12f),
                    profile.ArenaRadius * .48f);
            }
            landmarks.Sort(static (left, right) => left.RouteDistance.CompareTo(right.RouteDistance));
        }
        landmarks.Add(endgame with
        {
            Name = "Meridian Heart",
            Stage = ProgressionStage.Endgame,
            Pattern = LandmarkPattern.ConcentricCourt,
            RouteDistance = totalDistance,
            TargetDanger = endDanger,
        });
        if (profile.ContentDensity is not null)
            for (int index = 0; index < landmarks.Count; index++)
                landmarks[index] = landmarks[index] with { Id = WorldFeatureIdentity.Landmark(landmarks[index].Center) };
        return landmarks.ToArray();

        bool AddMilestone(ProgressionStage stage, LandmarkPattern pattern, string name, float target, float minimum, float maximum, float requestedRadius)
        {
            float minimumRadius = Math.Max(profile.ArenaExitWidth / 2f + profile.PlayerRadius, profile.PlayerRadius * 2f);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                float radius = Math.Max(minimumRadius, requestedRadius * (1f - attempt * 0.25f));
                int selected = -1;
                float bestScore = float.MaxValue;
                TilePosition[] selectedEntrances = [];
                for (int index = 1; index < primary.Tiles.Count - 1; index++)
                {
                    if ((index & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
                    float fraction = distances[index] / totalDistance;
                    if (fraction < minimum || fraction > maximum) continue;
                    var position = primary.Tiles[index];
                    if (traversal.ClearanceAt(position.X, position.Y) < radius + profile.PlayerRadius + profile.MinimumRouteWidth / 2f) continue;
                    if (Distance(position, entry) < radius + profile.MinimumRouteWidth * 2f ||
                        Distance(position, endgame.Center) < radius + endgame.Radius + profile.MinimumRouteWidth) continue;
                    if (landmarks.Any(previous => Distance(position, previous.Center) < radius + previous.Radius + profile.MinimumRouteWidth)) continue;
                    if (crossings is not null && crossings.Any(crossing => crossing.DistanceTo(position, tileSize) <= profile.PlayerRadius * 2f)) continue;

                    int before = index;
                    int after = index;
                    while (before > 0 && Distance(primary.Tiles[before - 1], position) <= radius) before--;
                    while (after + 1 < primary.Tiles.Count && Distance(primary.Tiles[after + 1], position) <= radius) after++;
                    if (before > 0) before--;
                    if (after + 1 < primary.Tiles.Count) after++;
                    if (Distance(primary.Tiles[before], primary.Tiles[after]) < profile.ArenaExitWidth) continue;
                    if (Distance(primary.Tiles[before], position) <= profile.ArenaExitWidth / 2f + profile.PlayerRadius ||
                        Distance(primary.Tiles[after], position) <= profile.ArenaExitWidth / 2f + profile.PlayerRadius) continue;
                    float score = Math.Abs(fraction - target);
                    if (score >= bestScore) continue;
                    bestScore = score;
                    selected = index;
                    selectedEntrances = [primary.Tiles[before], primary.Tiles[after]];
                }

                if (selected < 0) continue;
                landmarks.Add(new WorldLandmark(name, primary.Tiles[selected], radius, Array.AsReadOnly(selectedEntrances))
                {
                    Stage = stage,
                    Pattern = pattern,
                    RouteDistance = distances[selected],
                    TargetDanger = DangerAt(distances[selected] / totalDistance, startDanger, endDanger),
                });
                return true;
            }
            return false;
        }

        float Distance(TilePosition first, TilePosition second) =>
            MathF.Sqrt(CrossingPlanner.SquaredDistance(first, second)) * tileSize;
    }

    public static float DangerAt(float progress, float startDanger, float endDanger) =>
        startDanger + (endDanger - startDanger) * MathF.Pow(Math.Clamp(progress, 0f, 1f), 1.35f);
}
