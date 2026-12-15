namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeDiagnosticsSettlementTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Issued callbacks drain before readiness, preserving callback failure identity on both routes.</summary>
    [Theory]
    [MemberData(nameof(CallbackCases))]
    public async Task CommandReaderExecuting_CallbackSettlement_PreservesTheActualProducer(
        string target,
        bool hostRoute,
        string mode,
        string outcome
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(target, null, false, false, cancellationToken);
        var callback = new SettlementCallback(mode, outcome);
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

        using var loan = hostRoute
            ? preserving.ObserveEfCommands(frame.Lease, producer)
            : default;

        var diagnostics = hostRoute
            ? preserving
            : frame.Lease.CommandDiagnostics;

        await using var command = frame.Lease.NativeConnection.CreateCommand();
        command.Transaction = (MySqlTransaction?)frame.Lease.NativeTransaction;
        command.CommandText = ExpectedSql;
        var commandId = Guid.NewGuid();
        callback.Armed = true;
        _ = diagnostics.ShouldLogCommandExecute(DateTimeOffset.UtcNow);

        // Act
        var pending = Record
            .ExceptionAsync(async () =>
            {
                var result = mode is "sync"

                    // WHY: The sync profile must verify settlement and suppression of the synchronous Host callback.
                    // ReSharper disable once MethodHasAsyncOverloadWithCancellation
                    ? diagnostics.CommandReaderExecuting(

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
                        commandId,

                        // WHY: The suspended callback is released and joined before these captured command owners are
                        // disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        frame.Lease.Connection.ConnectionId,
                        DateTimeOffset.UtcNow,
                        CommandSource.Unknown)
                    : await diagnostics.CommandReaderExecutingAsync(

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
                        commandId,

                        // WHY: The suspended callback is released and joined before these captured command owners are
                        // disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        frame.Lease.Connection.ConnectionId,
                        DateTimeOffset.UtcNow,
                        CommandSource.Unknown,

                        // WHY: The suspended callback is released and joined before these captured command owners are
                        // disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        demand.Token);

                Assert.False(result.HasResult);
            })
            .AsTask();

        if (mode is "pending")
        {
            await callback.Entered.Task.WaitAsync(cancellationToken);

            // WHY: The test synchronously interrupts the pending native actor before releasing or inspecting cleanup.
            // ReSharper disable once MethodHasAsyncOverload
            demand.Cancel();
            Assert.False(pending.IsCompleted);
            Assert.NotNull(frame.Lease.ExecutionObservation);
            Assert.Null(producer.OriginalMetadataFailure());
            callback.Release.TrySetResult();
        }

        var failure = await pending;
        callback.Armed = false;
        var observedFailure = producer.OriginalMetadataFailure();

        // WHY: Release loan and producer before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        loan.Dispose();

        // WHY: The producer is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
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
        Assert.Equal(1, callback.Calls);
        Assert.Null(observedFailure);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.Null(frame.Lease.ExecutionObservation);
        Assert.True(boundary.GatesReleased);

        if (mode is not "sync")
        {
            Assert.Equal(demand.Token, callback.ReceivedToken);
        }

        switch (outcome)
        {
            case "success":
                Assert.Null(failure);
                break;
            case "failure":
                Assert.Same(callback.Primary, failure);
                break;
            case "rewrite":
                Assert.Equal(
                    GraphQueryFailureReason.QualificationUndetermined,
                    Assert.IsType<GraphQueryException>(failure)
                        .Reason);

                break;
            default:
                throw new InvalidOperationException("The callback outcome is absent.");
        }
    }
}
