namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeDiagnosticsSettlementTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rejected suppressed readers drain cleanup after cancellation without losing either error.</summary>
    [Theory]
    [MemberData(nameof(CleanupCases))]
    public async Task CommandReaderExecutingAsync_RejectedSuppressedReader_KeepsItsPrimaryAndCleanupOwners(
        string target,
        bool mutationCleanup
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(target, null, false, false, cancellationToken);
        var cleanup = new IOException("The transferred reader failed its owned cleanup.");
        var reader = new CleanupReader(cleanup);
        var callback = new SettlementCallback("pending", "rewrite") { Reader = reader };
        await using var context = database.CreateContext(interceptor: callback);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var producer = frame.Lease.BeginNativeMetadataRead(ExpectedSql, []);
        var preserving = Assert.IsType<MySqlGraphHostProofCommandDiagnostics>(
            context.GetService<IRelationalCommandDiagnosticsLogger>());

        var diagnostics = new MySqlGraphCommandDiagnostics(
            preserving,
            frame.Lease,
            null,
            mutationCleanup
                ? boundary
                : null);

        await using var command = frame.Lease.NativeConnection.CreateCommand();
        command.Transaction = (MySqlTransaction?)frame.Lease.NativeTransaction;
        command.CommandText = ExpectedSql;
        callback.Armed = true;
        _ = diagnostics.ShouldLogCommandExecute(DateTimeOffset.UtcNow);

        // Act
        var pending = Record
            .ExceptionAsync(async () => await diagnostics.CommandReaderExecutingAsync(

                // WHY: The suspended callback is released and joined before these captured command owners are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                frame.Lease.Connection,

                // WHY: The suspended callback is released and joined before these captured command owners are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                command,
                ExpectedSql,

                // WHY: The suspended callback is released and joined before these captured command owners are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                context,
                Guid.NewGuid(),

                // WHY: The suspended callback is released and joined before these captured command owners are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                frame.Lease.Connection.ConnectionId,
                DateTimeOffset.UtcNow,
                CommandSource.Unknown,

                // WHY: The suspended callback is released and joined before these captured command owners are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                demand.Token))
            .AsTask();

        await callback.Entered.Task.WaitAsync(cancellationToken);

        // WHY: The test synchronously interrupts the pending native actor before releasing or inspecting cleanup.
        // ReSharper disable once MethodHasAsyncOverload
        demand.Cancel();
        Assert.False(pending.IsCompleted);
        callback.Release.TrySetResult();
        await reader.Entered.Task.WaitAsync(cancellationToken);
        Assert.False(pending.IsCompleted);
        reader.Release.TrySetResult();
        var failure = await pending;
        callback.Armed = false;

        // WHY: Release producer before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        producer.Dispose();
        await frame.CompleteAsync(cancellationToken);
        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.CloseCompleted);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(demand.Token, callback.ReceivedToken);
        Assert.Equal(1, reader.DisposeCount);
        Assert.True(reader.IsClosed);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.True(boundary.GatesReleased);

        if (mutationCleanup)
        {
            Assert.IsType<GraphQueryException>(failure);
            var cleanupFailure = Assert.Single(boundary.CleanupFailures);
            Assert.Same(cleanup, cleanupFailure);
        }
        else
        {
            var aggregate = Assert.IsType<AggregateException>(failure);
            Assert.IsType<GraphQueryException>(aggregate.InnerExceptions[0]);
            Assert.Same(cleanup, aggregate.InnerExceptions[1]);
            Assert.Empty(boundary.CleanupFailures);
        }
    }
}
