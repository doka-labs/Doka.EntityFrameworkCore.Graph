namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexReadOperationTests
{
    private static readonly string[] s_cursorOnly = ["cursor"];

    /// <summary>A mapping failure survives native cursor and outer native-session disposal failures.</summary>
    [Fact]
    public async Task MoveNextAsync_BorrowedMappingFailure_PreservesBothCleanupFailures()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var probe = new Probe(cancellationToken);
        var primary = new IOException("mapping");
        var cursorCleanup = new IOException("cursor");
        var sessionCleanup = new IOException("session");
        probe.Cursor.DisposeFailure = cursorCleanup;
        probe.Session.DisposeFailure = sessionCleanup;
        var sequence = GraphNodeIndexReadOperation.ReadAsync(
            probe.Binding,
            probe.Platform,
            probe.Execution,
            (session, iterationCancellationToken) => GraphNodeIndexReadOperation.ReadInSessionAsync<int, int>(
                session,

                // WHY: The nested stream is consumed and disposed before the probe's outer using ends.
                // ReSharper disable once AccessToDisposedClosure
                probe.Execution,

                // WHY: The nested stream reads the cursor before the probe's outer using ends.
                // ReSharper disable once AccessToDisposedClosure
                _ => probe.Cursor,
                _ => throw primary,
                iterationCancellationToken),
            cancellationToken);

        await using var reader = sequence.GetAsyncEnumerator(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () => await reader.MoveNextAsync());

        // Assert
        var outer = Assert.IsType<AggregateException>(failure);
        var inner = Assert.IsType<AggregateException>(outer.InnerExceptions[0]);
        Assert.Same(primary, inner.InnerExceptions[0]);
        Assert.Same(cursorCleanup, inner.InnerExceptions[1]);
        Assert.Same(sessionCleanup, outer.InnerExceptions[1]);
        Assert.Equal(s_completeCleanup, probe.Trace);
        Assert.Equal(0, probe.Execution.RetainedRecords);
    }

    /// <summary>Borrowed stream disposal releases its records while preserving its caller's session.</summary>
    [Fact]
    public async Task MoveNextAsync_BorrowedEarlyDisposal_ReleasesLedgerAndPreservesSession()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        using var probe = new Probe(cancellation.Token);
        var sequence = GraphNodeIndexReadOperation.ReadInSessionAsync(
            probe.Session,
            probe.Execution,

            // WHY: This reader is explicitly disposed before the probe's outer using ends.
            // ReSharper disable once AccessToDisposedClosure
            _ => probe.Cursor,
            static value => value + 1,
            cancellation.Token);

        var reader = sequence.GetAsyncEnumerator(cancellation.Token);

        // Act
        var moved = await reader.MoveNextAsync();
        var value = reader.Current;
        var retainedWhileYielded = probe.Execution.RetainedRecords;

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        await reader.DisposeAsync();

        // Assert
        Assert.True(moved);
        Assert.Equal(8, value);
        Assert.Equal(2, retainedWhileYielded);
        Assert.Equal(0, probe.Execution.RetainedRecords);
        Assert.Equal(s_cursorOnly, probe.Trace);
        Assert.True(probe.Cursor.CancellationObservedDuringCleanup);
        Assert.False(probe.Session.CancellationObservedDuringCleanup);
    }
}
