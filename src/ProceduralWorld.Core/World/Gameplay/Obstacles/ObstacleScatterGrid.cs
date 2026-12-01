using ProceduralWorld.Core.Noise;

namespace ProceduralWorld.Core.World.Gameplay.Obstacles;

internal sealed class ObstacleScatterGrid
{
    private readonly string _ruleId;
    private readonly int _layerIndex;
    private readonly ArchetypeScatterLayer _layer;
    private readonly float _width;
    private readonly float _height;
    private readonly double _totalWeight;
    private readonly ulong _seed;
    private readonly GradientNoise _patch;

    internal ObstacleScatterGrid(string ruleId, int layerIndex, ArchetypeScatterLayer layer,
        float width, float height, ulong worldSeed)
    {
        _ruleId = ruleId;
        _layerIndex = layerIndex;
        _layer = layer;
        _width = width;
        _height = height;
        _totalWeight = layer.Archetypes.Sum(item => (double)item.Weight);

        double columns = Math.Ceiling(width / (double)layer.MinimumSpacing);
        double rows = Math.Ceiling(height / (double)layer.MinimumSpacing);
        if (columns * rows > 4096L * 4096)
            throw new GameplayGenerationException($"Scatter rule '{ruleId}' exceeds the supported cell count at this world size.");
        Columns = (int)columns;
        Rows = (int)rows;

        // FNV-1a over the stable catalogue ID. Adding or reordering other rules leaves this seed unchanged.
        const ulong fnvPrime = 1099511628211UL;
        ulong ruleHash = 14695981039346656037UL;
        foreach (char value in ruleId) ruleHash = unchecked((ruleHash ^ value) * fnvPrime);
        var seeds = new SplitMix64(worldSeed ^ ruleHash ^ unchecked((ulong)(layerIndex + 1) * 0x9E3779B97F4A7C15UL));
        _seed = seeds.NextULong();
        _patch = new GradientNoise(unchecked((int)seeds.NextUInt()));
    }

    internal int Columns { get; }
    internal int Rows { get; }

    internal ObstacleCandidate? Sample(int x, int y)
    {
        if ((uint)x >= (uint)Columns || (uint)y >= (uint)Rows || _layer.PatchCoverage == 0f) return null;
        var random = new SplitMix64(_seed ^ ((ulong)(uint)x << 32) ^ (uint)y);
        float worldX = (x + 0.15f + 0.7f * random.NextFloat()) * _layer.MinimumSpacing;
        float worldY = (y + 0.15f + 0.7f * random.NextFloat()) * _layer.MinimumSpacing;
        if (worldX >= _width || worldY >= _height) return null;

        if (_layer.PatchCoverage < 1f)
        {
            float patch = _patch.Sample(worldX / _layer.PatchWavelength, worldY / _layer.PatchWavelength) * 0.5f + 0.5f;
            if (patch < 1f - _layer.PatchCoverage) return null;
        }

        double remainingWeight = random.NextFloat() * _totalWeight;
        var archetype = _layer.Archetypes[^1].Archetype;
        foreach (var item in _layer.Archetypes)
        {
            remainingWeight -= item.Weight;
            if (remainingWeight >= 0d) continue;
            archetype = item.Archetype;
            break;
        }
        float scale = random.Range(0.85f, 1.15f);
        int variant = (int)(random.NextUInt() % (uint)archetype.Variants);
        float rotation = archetype.Rotation switch
        {
            ObstacleRotation.QuarterTurns => random.NextUInt() % 4 * 90f,
            ObstacleRotation.Free => random.NextFloat() * 360f,
            _ => 0f,
        };
        return new(_ruleId, _layerIndex, x, y, archetype, worldX, worldY, scale, variant, rotation, _layer.MinimumSpacing);
    }
}
