namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Exercises exact start/publication/closure order without timing or scheduling thresholds.</summary>
public sealed class GraphOnlinePhaseExecutionTests
{
    [Fact]
    public void Begin_SealingBeforeStart_PreventsDelayedExecution()
    {
        // Arrange
        var owner = new GraphOnlinePhaseExecution();
        var closure = owner.Seal();

        // Act
        var failure = Record.Exception(() => { _ = owner.Begin(TestContext.Current.CancellationToken); });

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.False(closure.Started);
        Assert.False(closure.WasRunning);
        Assert.True(closure.Pending.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Seal_SealingBetweenReservationAndNativeTaskPublication_StillDrainsNativeWork()
    {
        // Arrange
        var owner = new GraphOnlinePhaseExecution();
        var pending = owner.Begin(TestContext.Current.CancellationToken);
        var native = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var closure = owner.Seal();
        var waitingBeforePublication = !closure.Pending.IsCompleted;
        owner.Publish(native.Task);
        var waitingForNativeCompletion = !closure.Pending.IsCompleted;
        native.SetResult();
        await closure.Pending;

        // Assert
        Assert.Same(pending, closure.Pending);
        Assert.True(closure.Started);
        Assert.True(closure.WasRunning);
        Assert.True(waitingBeforePublication);
        Assert.True(waitingForNativeCompletion);
        Assert.True(pending.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Publish_SealedStarted_WorkRetainsItsExactNativeFailure()
    {
        // Arrange
        var owner = new GraphOnlinePhaseExecution();
        var expected = new InvalidOperationException("The original native phase failure.");
        _ = owner.Begin(TestContext.Current.CancellationToken);
        var closure = owner.Seal();

        // Act
        owner.Publish(Task.FromException(expected));
        var failure = await Record.ExceptionAsync(() => closure.Pending);

        // Assert
        Assert.Same(expected, failure);
        Assert.True(closure.Started);
        Assert.True(closure.WasRunning);
    }

    [Fact]
    public async Task Begin_RepeatedStart_RemainsPoisonedAfterTheOriginalNativeTaskSucceeds()
    {
        // Arrange
        var owner = new GraphOnlinePhaseExecution();
        var pending = owner.Begin(TestContext.Current.CancellationToken);

        // Act
        var failure = Record.Exception(() => { _ = owner.Begin(TestContext.Current.CancellationToken); });
        owner.Publish(Task.CompletedTask);
        await pending;
        var closure = owner.Seal();

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Same(failure, owner.Failure);
        Assert.True(closure.Started);
        Assert.False(closure.WasRunning);
    }

    [Fact]
    public async Task Publish_PublishedNativeCancellation_KeepsTaskCancellationAndOriginalExceptionIdentity()
    {
        // Arrange
        var owner = new GraphOnlinePhaseExecution();
        var expected = new OperationCanceledException();
        var pending = owner.Begin(TestContext.Current.CancellationToken);

        // Act
        owner.Publish(CancelAsync(expected, TestContext.Current.CancellationToken));
        var failure = await Record.ExceptionAsync(() => owner.Seal()
            .Pending);

        // Assert
        Assert.Same(expected, failure);
        Assert.True(pending.IsCanceled);
    }

    /// <summary>Canceled admission publishes no pending operation and retains the exact failure for sealing.</summary>
    [Fact]
    public void Begin_CanceledAdmission_RetainsItsFailureWithoutPublishingWork()
    {
        // Arrange
        var owner = new GraphOnlinePhaseExecution();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => { _ = owner.Begin(cancellation.Token); });
        var closure = owner.Seal();

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(failure)
                .CancellationToken);

        Assert.Same(failure, owner.Failure);
        Assert.False(closure.Started);
        Assert.True(closure.Pending.IsCompletedSuccessfully);
    }

    private static async Task CancelAsync(
        OperationCanceledException failure,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Yield();

        throw failure;
    }
}
