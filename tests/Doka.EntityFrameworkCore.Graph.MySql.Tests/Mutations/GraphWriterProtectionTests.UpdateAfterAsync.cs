namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
    /// <summary>Preserves an independent observer invalid-state error after W succeeds.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task UpdateAfterAsync_SuccessfulWaiter_DoesNotHideTheObserversIndependentInvalidTransactionState(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext(tenant: 2);
        await using var writer = fixture.CreateContext(tenant: 2);
        await using var observer = fixture.CreateContext();
        await OpenActorsAsync(host, writer, observer, IsolationLevel.RepeatableRead, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: This real observer transaction intentionally violates the diagnostic API's independent-session rule.
        await using var invalidObserver = await observer.Database.BeginTransactionAsync(cancellationToken);
        var holding = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writing = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        var startWriter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<int>? pending = null;
        Task<WriterLockWaitObservation?>? observing = null;
        Exception? observed;
        int affected;
        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            pending = UpdateAfterAsync(writer, startWriter.Task, watchdog.Token);
            observing = ObserveCompletionOrWaitAsync(
                observer,
                pending,
                writing.ConnectionId,
                holding.ConnectionId,
                watchdog.Token,
                async callbackCancellationToken =>
                {
                    readEntered.TrySetResult();
                    await finishRead.Task.WaitAsync(callbackCancellationToken);

                    return await WriterReadBasisFixture.ReadLockWaitAsync(

                        // WHY: The finally block releases and joins the observation task before this observer context
                        // is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        observer,
                        writing.ConnectionId,
                        holding.ConnectionId,
                        callbackCancellationToken);
                });

            await readEntered.Task.WaitAsync(watchdog.Token);
            startWriter.TrySetResult();
            affected = await pending;
            finishRead.TrySetResult();
            observed = await Record.ExceptionAsync(async () => await observing);
        }
        finally
        {
            startWriter.TrySetResult();
            finishRead.TrySetResult();

            try
            {
                await ReleaseAndDrainAsync(holder, ended: false, pending, primary: null);
            }
            finally
            {
                if (observing is not null)
                {
                    // WHY: Drain the observation task without replacing the primary failure already owned above.
                    _ = await Record.ExceptionAsync(async () => await observing);
                }
            }
        }

        // Assert
        Assert.Equal(1, affected);
        Assert.IsType<InvalidOperationException>(observed);
        Assert.True(pending.IsCompletedSuccessfully);
        Assert.True(observing.IsCompleted);
        AssertReadersClosed(fixture, host, writer, observer);
    }
}
