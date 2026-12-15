using Sia.Asset;
using Xunit;

namespace Sia.Rendering.Debug.Tests;

public sealed class AssetLeasePoolTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(5);

    private sealed class Resource(Func<ValueTask>? release = null) : IAsyncDisposable
    {
        public int Releases { get; private set; }

        public ValueTask DisposeAsync()
        {
            Releases++;
            return release?.Invoke() ?? default;
        }
    }

    [Fact]
    public async Task CancellingOneWaiterPreservesSharedPreparationAndOutstandingLeases()
    {
        using var stop = new CancellationTokenSource();
        var prepared = new TaskCompletionSource<Resource>(TaskCreationOptions.RunContinuationsAsynchronously);
        var starts = 0;
        var pool = new AssetLeasePool<int, Resource>((_, token) => {
            starts++;
            return prepared.Task.WaitAsync(token);
        });

        var cancelled = pool.AcquireAsync(1, stop.Token).AsTask();
        var waiting = pool.AcquireAsync(1).AsTask();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(s_timeout));
        var resource = new Resource();
        prepared.SetResult(resource);
        var first = await waiting.WaitAsync(s_timeout);
        var second = await pool.AcquireAsync(1);
        Assert.Same(first.Value, second.Value);
        Assert.Equal(1, starts);

        await first.DisposeAsync();
        var closing = pool.DisposeAsync().AsTask();
        Assert.False(closing.IsCompleted);
        Assert.Equal(0, resource.Releases);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => pool.AcquireAsync(1).AsTask());
        await second.DisposeAsync();
        await closing.WaitAsync(s_timeout);
        Assert.Equal(1, resource.Releases);
    }

    [Fact]
    public async Task ReplacementWaitsForALateResultOfCancelledPreparationToBeReleased()
    {
        using var stop = new CancellationTokenSource();
        var prepared = new TaskCompletionSource<Resource>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new Resource(() => {
            releasing.SetResult();
            return new(finish.Task);
        });
        var next = new Resource();
        var token = CancellationToken.None;
        var starts = 0;
        var pool = new AssetLeasePool<int, Resource>((_, cancellation) => {
            if (++starts > 1) return Task.FromResult(next);
            token = cancellation;
            return prepared.Task;
        });

        var cancelled = pool.AcquireAsync(1, stop.Token).AsTask();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(s_timeout));
        Assert.True(token.IsCancellationRequested);
        var replacement = pool.AcquireAsync(1).AsTask();
        prepared.SetResult(late);
        await releasing.Task.WaitAsync(s_timeout);
        Assert.Equal(1, starts);
        Assert.False(replacement.IsCompleted);
        finish.SetResult();
        var lease = await replacement.WaitAsync(s_timeout);
        Assert.Same(next, lease.Value);
        Assert.Equal(2, starts);
        await lease.DisposeAsync();
        await pool.DisposeAsync().AsTask().WaitAsync(s_timeout);
        Assert.Equal(1, late.Releases);
        Assert.Equal(1, next.Releases);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CloseReportsEveryCleanupFailureAndRepeatedReleaseKeepsItsOwnError(int count)
    {
        var errors = new[] { new IOException("first"), new IOException("second") };
        var pool = new AssetLeasePool<int, Resource>((key, _) =>
            Task.FromResult(new Resource(() => ValueTask.FromException(errors[key]))));
        var leases = new AssetLeasePool<int, Resource>.Lease[count];
        for (var i = 0; i < count; i++) leases[i] = await pool.AcquireAsync(i);
        var closing = pool.DisposeAsync().AsTask();

        for (var i = 0; i < count; i++) {
            var lease = leases[i];
            Assert.Same(errors[i], await Assert.ThrowsAsync<IOException>(() => lease.DisposeAsync().AsTask()));
            Assert.Same(errors[i], await Assert.ThrowsAsync<IOException>(() => lease.DisposeAsync().AsTask()));
        }
        if (count == 1) Assert.Same(errors[0], await Assert.ThrowsAsync<IOException>(() => closing.WaitAsync(s_timeout)));
        else {
            var aggregate = await Assert.ThrowsAsync<AggregateException>(() => closing.WaitAsync(s_timeout));
            Assert.Equal(errors, aggregate.InnerExceptions);
        }
    }

    [Fact]
    public async Task CloseJoinsCancellationAndReleasesALateValueEvenWhenBothFail()
    {
        var cancelled = new IOException("cancel");
        var cleanup = new IOException("dispose");
        var prepared = new TaskCompletionSource<Resource>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resource = new Resource(() => throw cleanup);
        var pool = new AssetLeasePool<int, Resource>((_, token) => {
            token.Register(() => throw cancelled);
            return prepared.Task;
        });

        var waiting = pool.AcquireAsync(1).AsTask();
        var closing = pool.DisposeAsync().AsTask();
        Assert.False(closing.IsCompleted);
        prepared.SetResult(resource);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting.WaitAsync(s_timeout));
        var failure = await Assert.ThrowsAsync<AggregateException>(() => closing.WaitAsync(s_timeout));
        Assert.Contains(cancelled, failure.Flatten().InnerExceptions);
        Assert.Contains(cleanup, failure.Flatten().InnerExceptions);
        Assert.Equal(1, resource.Releases);
    }

    [Fact]
    public async Task SynchronousFactoryFailureAllowsRetryForTheSameKey()
    {
        var error = new IOException("prepare");
        var attempts = 0;
        await using var pool = new AssetLeasePool<int, Resource>((_, _) =>
            ++attempts == 1 ? throw error : Task.FromResult(new Resource()));

        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => pool.AcquireAsync(1).AsTask().WaitAsync(s_timeout)));
        await using var lease = await pool.AcquireAsync(1).AsTask().WaitAsync(s_timeout);
        Assert.Equal(2, attempts);
    }
}
