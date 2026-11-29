namespace Doka.Graph.Consumer.Tests;

/// <summary>Exercises the same cancellation owner compiled into all executable samples.</summary>
public sealed class SampleCancellationTests
{
    /// <summary>An event callback captured before disposal remains safe when dispatched after unsubscription.</summary>
    [Fact]
    public void Dispose_DispatchedLateCancellation_DoesNotAccessDisposedSource()
    {
        // Arrange
        var owner = new SampleCancellation();
        var originalToken = owner.Token;
        Action dispatched = owner.Cancel;

        // Act
        owner.Dispose();
        var failure = Record.Exception(dispatched);
        owner.Dispose();

        // Assert
        Assert.Null(failure);
        Assert.Equal(originalToken, owner.Token);
        Assert.False(owner.IsCancellationRequested);
    }

    /// <summary>Coordinated cancellation and disposal complete safely while a token callback is active.</summary>
    [Fact]
    public async Task Run_ConcurrentCancellationAndDisposal_CompleteSafely()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var owner = new SampleCancellation();
        var originalToken = owner.Token;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposalStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = originalToken.Register(() =>
        {
            entered.SetResult();
            release
                .Task
                .GetAwaiter()
                .GetResult();
        });

        Task? cancelling = null;
        Task? disposing = null;

        // Act
        try
        {
            cancelling = Task.Run(owner.Cancel, cancellationToken);
            await entered.Task.WaitAsync(cancellationToken);
            disposing = Task.Run(
                () =>
                {
                    disposalStarted.SetResult();

                    // WHY: The finally block joins this deliberate disposal task before the outer owner is released.
                    // ReSharper disable once AccessToDisposedClosure
                    // ReSharper disable once DisposeOnUsingVariable
                    owner.Dispose();
                },
                cancellationToken);

            await disposalStarted.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            // WHY: Test cancellation must not strand either the callback or the owner waiting for its lock.
            release.TrySetResult();

            await Task.WhenAll(cancelling ?? Task.CompletedTask, disposing ?? Task.CompletedTask);
        }

        var lateFailure = Record.Exception(owner.Cancel);

        // Assert
        Assert.Null(lateFailure);
        Assert.True(originalToken.IsCancellationRequested);
        Assert.Equal(originalToken, owner.Token);
    }
}
