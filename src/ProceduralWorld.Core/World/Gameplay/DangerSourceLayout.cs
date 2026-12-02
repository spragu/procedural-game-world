namespace ProceduralWorld.Core.World.Gameplay;

internal sealed class DangerSourceLayout
{
    private readonly int _width;
    private readonly int _height;
    private readonly float _widthRatio;
    private readonly float _heightRatio;
    private readonly WorldTerrainLayout? _terrainLayout;

    private DangerSourceLayout(WorldMap map, IReadOnlyList<DangerSource> sources)
    {
        _width = map.Width;
        _height = map.Height;
        int longest = Math.Max(_width, _height);
        _widthRatio = _width / (float)longest;
        _heightRatio = _height / (float)longest;
        _terrainLayout = map.Options.TerrainLayout;
        Sources = sources;
    }

    internal IReadOnlyList<DangerSource> Sources { get; }

    internal static bool HasSpatialSources(WorldGenerationOptions options) =>
        options.DangerSources is not null and not [{ IsCenteredRadial: true }];

    internal static DangerSourceLayout? From(WorldMap map) => HasSpatialSources(map.Options)
        ? new DangerSourceLayout(map, map.Options.DangerSources!) : null;

    internal float DistanceSquared(TilePosition position, int sourceIndex) => Sources[sourceIndex].DistanceSquared(
        position.X / (float)(_width - 1), position.Y / (float)(_height - 1), _widthRatio, _heightRatio);

    internal (int Index, float DistanceSquared) Nearest(TilePosition position)
    {
        int nearest = 0;
        float distance = DistanceSquared(position, 0);
        for (int index = 1; index < Sources.Count; index++)
        {
            float candidate = DistanceSquared(position, index);
            if (candidate >= distance) continue;
            (nearest, distance) = (index, candidate);
        }
        return (nearest, distance);
    }

    internal TilePosition LoopCenter() => _terrainLayout == WorldTerrainLayout.Frontier
        ? new(_width / 2, _height / 2)
        : new((int)MathF.Round(Sources.Average(source => source.Points.Average(point => point.X)) * (_width - 1)),
            (int)MathF.Round(Sources.Average(source => source.Points.Average(point => point.Y)) * (_height - 1)));
}
