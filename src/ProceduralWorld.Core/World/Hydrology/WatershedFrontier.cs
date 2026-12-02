using System.Numerics;

namespace ProceduralWorld.Core.World.Hydrology;

/// <summary>Radix buckets for the priority flood's nondecreasing elevation and tile keys.</summary>
internal sealed class WatershedFrontier
{
    private readonly List<ulong>?[] _buckets = new List<ulong>[65];
    private ulong _last;

    public int Count { get; private set; }

    public void Enqueue(int index, float elevation)
    {
        // Sort the exact IEEE-754 elevation as an integer and retain the original tile tie-break.
        // Equal heights enter up front or through the separate FIFO depression queue.
        uint bits = elevation == 0f ? 0 : BitConverter.SingleToUInt32Bits(elevation);
        uint ordered = (bits & 0x80000000u) != 0 ? ~bits : bits ^ 0x80000000u;
        ulong key = (ulong)ordered << 32 | (uint)index;
        if (key < _last) throw new InvalidOperationException("Watershed frontier priorities must advance monotonically.");
        Insert(key);
        Count++;
    }

    public int Dequeue()
    {
        if (Count == 0) throw new InvalidOperationException("The watershed frontier is empty.");
        if (_buckets[0] is not { Count: > 0 })
        {
            int bucket = 1;
            while (_buckets[bucket] is not { Count: > 0 }) bucket++;
            var entries = _buckets[bucket]!;
            _last = ulong.MaxValue;
            foreach (ulong key in entries) _last = Math.Min(_last, key);
            foreach (ulong key in entries) Insert(key);
            entries.Clear();
        }

        var ready = _buckets[0]!;
        ulong next = ready[^1];
        ready.RemoveAt(ready.Count - 1);
        Count--;
        return (int)(uint)next;
    }

    private void Insert(ulong key)
    {
        ulong difference = key ^ _last;
        int bucket = difference == 0 ? 0 : BitOperations.Log2(difference) + 1;
        (_buckets[bucket] ??= []).Add(key);
    }
}
