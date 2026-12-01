namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
    /// <summary>Guards diagnostic ownership when a native waiter faults at an awaited boundary.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task FailDuplicateAfterAsync_Observer_RemainsOwnedUntilItsAwaitedReadEndsAfterANativeWaiterFault(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await using var writer = fixture.CreateContext();
        await using var observer = fixture.CreateContext();
        await OpenActorsAsync(host, writer, observer, IsolationLevel.RepeatableRead, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var holding = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writing = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        var startWriter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<int>? pending = null;
        Task<WriterLockWaitObservation?>? observing = null;
        Exception? original = null;
        Exception? observed;
        bool returnedBeforeReadEnded;
        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            pending = FailDuplicateAfterAsync(writer, startWriter.Task, watchdog.Token);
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

                    try
                    {
                        return await WriterReadBasisFixture.ReadLockWaitAsync(

                            // WHY: The finally block releases and joins the observation task before this observer
                            // context is disposed.
                            // ReSharper disable once AccessToDisposedClosure
                            observer,
                            writing.ConnectionId,
                            holding.ConnectionId,
                            callbackCancellationToken);
                    }
                    finally
                    {
                        readEnded.TrySetResult();
                    }
                });

            await readEntered.Task.WaitAsync(watchdog.Token);
            startWriter.TrySetResult();
            original = await Record.ExceptionAsync(async () => await pending);

            // WHY: Both handshakes are known: W has faulted, but the diagnostic read has not been released.
            returnedBeforeReadEnded = observing.IsCompleted;
            finishRead.TrySetResult();
            observed = await Record.ExceptionAsync(async () => await observing);
        }
        finally
        {
            startWriter.TrySetResult();
            finishRead.TrySetResult();

            try
            {
                await ReleaseAndDrainAsync(holder, ended: false, pending, original);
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
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(original)
                .Number);

        Assert.Same(original, observed);
        Assert.False(returnedBeforeReadEnded);
        Assert.True(readEnded.Task.IsCompletedSuccessfully);
        Assert.True(observing.IsCompleted);
        AssertReadersClosed(fixture, host, writer, observer);
    }
}
