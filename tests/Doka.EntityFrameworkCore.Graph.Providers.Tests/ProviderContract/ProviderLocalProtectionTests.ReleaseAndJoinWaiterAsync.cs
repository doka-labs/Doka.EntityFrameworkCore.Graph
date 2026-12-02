namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderLocalProtectionTests
{
    /// <summary>A failed rollback cancels and joins only the owned waiter, retaining every failure.</summary>
    [Fact]
    public async Task ReleaseAndJoinWaiterAsync_FailedRollback_CancelsAndJoinsTheOwnedWaiterWithoutLosingFailures()
    {
        // Arrange
        using var waiterCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var primary = new InvalidOperationException("observer failure");
        var rollbackFailure = new InvalidOperationException("rollback failure");
        var callbackFailure = new InvalidOperationException("cancellation callback failure");
        var operationFailure = new OperationCanceledException("waiter cancellation", waiterCancellation.Token);
        await using var completionRegistration =
            waiterCancellation.Token.Register(() => waiter.TrySetException(operationFailure));

        await using var failingRegistration = waiterCancellation.Token.Register(() => throw callbackFailure);

        // Act
        var failure = await ReleaseAndJoinWaiterAsync(
            () => Task.FromException(rollbackFailure),
            waiterCancellation,
            waiter.Task,
            primary);

        // Assert
        Assert.True(waiterCancellation.IsCancellationRequested);
        Assert.True(waiter.Task.IsCompleted);
        var failures = Assert
            .IsType<AggregateException>(failure)
            .Flatten()
            .InnerExceptions;

        Assert.Equal(4, failures.Count);
        Assert.Contains(failures, candidateFailure => ReferenceEquals(primary, candidateFailure));
        Assert.Contains(failures, candidateFailure => ReferenceEquals(rollbackFailure, candidateFailure));
        Assert.Contains(failures, candidateFailure => ReferenceEquals(callbackFailure, candidateFailure));
        Assert.Contains(failures, candidateFailure => ReferenceEquals(operationFailure, candidateFailure));
    }

    /// <summary>Ordinary blocker release joins its operation without canceling its owned waiter.</summary>
    [Fact]
    public async Task ReleaseAndJoinWaiterAsync_SuccessfulRollback_DoesNotCancelTheOwnedWaiter()
    {
        // Arrange
        using var waiterCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        var rollbackCalled = false;

        // Act
        var failure = await ReleaseAndJoinWaiterAsync(
            () =>
            {
                rollbackCalled = true;

                return Task.CompletedTask;
            },
            waiterCancellation,
            Task.CompletedTask,
            null);

        // Assert
        Assert.True(rollbackCalled);
        Assert.False(waiterCancellation.IsCancellationRequested);
        Assert.Null(failure);
    }
}
