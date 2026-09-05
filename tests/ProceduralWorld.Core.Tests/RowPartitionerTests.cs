using System.Collections.Concurrent;
using ProceduralWorld.Core.Threading;

namespace ProceduralWorld.Core.Tests;

public sealed class RowPartitionerTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(63, 4)]
    [InlineData(64, 2)]
    [InlineData(65, 4)]
    [InlineData(129, 1)]
    [InlineData(129, 4)]
    public void ProcessesEveryRowExactlyOnce(int rowCount, int maxDegree)
    {
        var visits = new int[rowCount];

        RowPartitioner.For(rowCount, maxDegree, row => Interlocked.Increment(ref visits[row]));

        Assert.All(visits, count => Assert.Equal(1, count));
    }

    [MultiCoreFact]
    public void ParallelPathActuallyUsesSeparateWorkers()
    {
        var threads = new ConcurrentDictionary<int, byte>();

        RowPartitioner.For(129, 2, _ => threads.TryAdd(Environment.CurrentManagedThreadId, 0));

        Assert.Equal(2, threads.Count);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(129, 1)]
    [InlineData(129, 4)]
    public void CancellationPreservesTokenAndJoinsWorkers(int rowCount, int maxDegree)
    {
        using var cancellation = new CancellationTokenSource();
        int activeBodies = 0;

        var exception = Assert.Throws<OperationCanceledException>(() =>
            RowPartitioner.For(rowCount, maxDegree, row =>
            {
                Interlocked.Increment(ref activeBodies);
                try
                {
                    if (row == 0) cancellation.Cancel();
                }
                finally
                {
                    Interlocked.Decrement(ref activeBodies);
                }
            }, cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref activeBodies));
    }

    [Fact]
    public void PreCancelledWorkDoesNotInvokeBody()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        int visits = 0;

        Assert.Throws<OperationCanceledException>(() =>
            RowPartitioner.For(129, 4, _ => Interlocked.Increment(ref visits), cancellation.Token));

        Assert.Equal(0, visits);
    }

    [MultiCoreFact]
    public void WorkerFailureDoesNotPoisonNextCall()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            RowPartitioner.For(129, 2, row =>
            {
                if (row == 0) throw new InvalidDataException("Test failure");
            }));

        Assert.IsType<InvalidDataException>(exception.InnerException);
        int visits = 0;
        RowPartitioner.For(129, 2, _ => Interlocked.Increment(ref visits));
        Assert.Equal(129, visits);
    }
}