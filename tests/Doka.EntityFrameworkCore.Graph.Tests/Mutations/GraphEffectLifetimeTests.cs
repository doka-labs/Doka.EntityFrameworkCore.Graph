namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks cancellation only after started effect reads settle and mandatory draining completes.</summary>
public sealed class GraphEffectLifetimeTests
{
    /// <summary>A canceled caller cannot abandon native work or publish its later successful count.</summary>
    [Fact]
    public async Task TrackAsync_CanceledCount_RemainsOwnedUntilItsSuccessfulOperationSettles()
    {
        // Arrange
        var lifetime = new GraphEffectLifetime();
        var operation = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();

        // Act
        var tracked = lifetime.TrackAsync(operation.Task, cancellation.Token);

        // WHY: Inject cancellation synchronously while the native count is unresolved, then observe draining before
        // settling it.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var closing = lifetime
            .CloseAsync()
            .AsTask();

        var trackWaited = !tracked.IsCompleted;
        var closeWaited = !closing.IsCompleted;
        operation.SetResult(42);
        var failure = await Record.ExceptionAsync(() => tracked);
        var cleanup = await Record.ExceptionAsync(() => closing);

        // Assert
        Assert.True(trackWaited);
        Assert.True(closeWaited);
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(failure)
                .CancellationToken);

        Assert.Null(cleanup);
    }

    /// <summary>The original operation failure retains priority over a later caller cancellation.</summary>
    [Fact]
    public async Task TrackAsync_OriginalCountFailure_WinsOverCancellationAndStillDrains()
    {
        // Arrange
        var lifetime = new GraphEffectLifetime();
        var operation = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var primary = new IOException("The native count failed.");
        using var cancellation = new CancellationTokenSource();

        // Act
        var tracked = lifetime.TrackAsync(operation.Task, cancellation.Token);

        // WHY: Inject cancellation synchronously while the native count is unresolved, then observe draining before
        // settling it.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var closing = lifetime
            .CloseAsync()
            .AsTask();

        var closeWaited = !closing.IsCompleted;
        operation.SetException(primary);
        var failure = await Record.ExceptionAsync(() => tracked);
        var cleanup = await Record.ExceptionAsync(() => closing);

        // Assert
        Assert.True(closeWaited);
        Assert.Same(primary, failure);
        Assert.Same(primary, cleanup);
    }

    /// <summary>Concurrent completion and closing never corrupt the registered readers.</summary>
    [Fact]
    public async Task CloseAsync_ConcurrentTrackedCompletion_RemovesEveryRegistrationExactlyOnce()
    {
        // Arrange
        const int iterations = 5000;
        var cleanups = new List<Exception?>(iterations);
        var primary = new IOException("The native count failed.");

        // Act
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            var lifetime = new GraphEffectLifetime();
            var operation = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellation = new CancellationTokenSource();
            var tracked = lifetime.TrackAsync(operation.Task, cancellation.Token);
            await cancellation.CancelAsync();
            var closing = lifetime
                .CloseAsync()
                .AsTask();

            operation.SetException(primary);
            _ = await Record.ExceptionAsync(() => tracked);
            cleanups.Add(await Record.ExceptionAsync(() => closing));
        }

        // Assert
        Assert.All(cleanups, cleanup => Assert.Same(primary, cleanup));
    }

    /// <summary>A settled successful count preserves the original value when its caller is not canceled.</summary>
    [Fact]
    public async Task TrackAsync_SuccessfulCount_PublishesItsValueAndReleasesLifetimeRegistration()
    {
        // Arrange
        var lifetime = new GraphEffectLifetime();
        var operation = Task.FromResult(42L);

        // Act
        var result = await lifetime.TrackAsync(operation, TestContext.Current.CancellationToken);
        await lifetime.CloseAsync();

        // Assert
        Assert.Equal(42L, result);
    }
}
