namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks the shared native callback owner and exact source receipts on actual held leases.</summary>
public sealed class GraphNativeDiagnosticsSettlementTests
{
    private const string ExpectedSql = "SELECT 1";
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the existing native database owner for callback and receipt qualification.</summary>
    /// <param name="fixture">The owner of isolated databases on the selected native profiles.</param>
    public GraphNativeDiagnosticsSettlementTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets both diagnostics routes with synchronous, completed and suspended callbacks.</summary>
    public static TheoryData<string, bool, string, string> CallbackCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var hostRoute in new[] { false, true })
                {
                    foreach (var mode in new[] { "sync", "completed", "pending" })
                    {
                        foreach (var outcome in new[] { "success", "failure", "rewrite" })
                        {
                            cases.Add(target.Alias, hostRoute, mode, outcome);
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Gets independent ordinary aggregation and mutation-boundary cleanup ownership.</summary>
    public static TheoryData<string, bool> CleanupCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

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
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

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
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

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
            .ExceptionAsync(async () =>
                await diagnostics.CommandReaderExecutingAsync(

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

    /// <summary>Only the rejected replacement command is closed before EF owns the initialized reader path.</summary>
    [Theory]
    [MemberData(nameof(CleanupCases))]
    public async Task CommandInitialized_RejectedInitializedReplacement_KeepsItsExactCleanupAndBalanceReference(
        string target,
        bool mutationCleanup
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(target, null, false, false, cancellationToken);
        var cleanup = new IOException("The rejected replacement command failed cleanup.");
        var replacement = new RejectedCommand(cleanup);
        var callback = new SettlementCallback("completed", "success") { Replacement = replacement };
        await using var context = database.CreateContext(interceptor: callback);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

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

        // Act
        var failure = Record.Exception(() => diagnostics.CommandInitialized(

            // WHY: Record.Exception completes command initialization before the command, context and frame are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            frame.Lease.Connection,

            // WHY: Record.Exception completes command initialization before the command, context and frame are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            command,
            DbCommandMethod.ExecuteReader,

            // WHY: Record.Exception completes command initialization before the command, context and frame are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            context,
            Guid.NewGuid(),

            // WHY: Record.Exception completes command initialization before the command, context and frame are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            frame.Lease.Connection.ConnectionId,
            DateTimeOffset.UtcNow,
            TimeSpan.Zero,
            CommandSource.Unknown));

        callback.Armed = false;
        var actual = failure ?? throw new InvalidOperationException("The redirected replacement was accepted.");
        var firstBalance = diagnostics.TakeRejectedReaderCreation(actual);
        var secondBalance = diagnostics.TakeRejectedReaderCreation(actual);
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
        Assert.Equal(1, replacement.DisposeCount);
        Assert.True(firstBalance);
        Assert.False(secondBalance);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.True(boundary.GatesReleased);

        if (mutationCleanup)
        {
            Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            var cleanupFailure = Assert.Single(boundary.CleanupFailures);
            Assert.Same(cleanup, cleanupFailure);
        }
        else
        {
            var aggregate = Assert.IsType<AggregateException>(failure);
            Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(aggregate.InnerExceptions[0])
                    .Reason);

            Assert.Same(cleanup, aggregate.InnerExceptions[1]);
            Assert.Empty(boundary.CleanupFailures);
        }
    }

    /// <summary>A completed same-table prefix cannot authorize another graph operand on the same frame.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task TryRequireSourceScope_ForeignCatalogReceipt_CannotReplaceTheCurrentGraphScope(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(target, null, false, false, cancellationToken);
        await using var context = database.CreateContext();
        context.AddRange(new NativeGraphInstance { Id = 702L }, new NativeGraphInstance { Id = 703L });
        await context.SaveChangesAsync(cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        using var first = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 702L, cancellationToken);
        using var second = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 703L, cancellationToken);
        var source = binding.Descriptor.Sources.First(value => value.Kind is GraphSourceKind.Instance);
        var firstProtection = first.Protection;
        var secondProtection = second.Protection;
        var original = secondProtection.TryRequireSourceScope(source);
        var prefix = firstProtection.TryRequireSourceScope(source);
        Assert.NotNull(original);
        Assert.NotNull(prefix);
        var table = new MySqlGraphMutationTable(source.Metadata, context.GetService<ISqlGenerationHelper>());
        prefix.RequireCurrent(frame, table);
        var firstCatalog = PrivateField(firstProtection, "_sourceWitnesses");
        var secondCatalog = PrivateField(secondProtection, "_sourceWitnesses");
        var firstWitnesses = Assert.IsType<IDictionary>(
            PrivateField(firstCatalog, "_witnesses"),
            exactMatch: false);

        var secondWitnesses = Assert.IsType<IDictionary>(
            PrivateField(secondCatalog, "_witnesses"),
            exactMatch: false);

        var ownWitness = secondWitnesses[source];
        Exception? failure;

        // Act
        try
        {
            // WHY: Inject the genuine same-frame/same-table receipt through the private memo,
            // bypassing only acquisition. The public consumption boundary must still reject it.
            secondWitnesses[source] = firstWitnesses[source];
            failure = Record.Exception(() => secondProtection.TryRequireSourceScope(source));
        }
        finally
        {
            secondWitnesses[source] = ownWitness;
        }

        Assert.Same(original, secondProtection.TryRequireSourceScope(source));

        // WHY: Release second and first before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();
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
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.True(boundary.GatesReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    private static object PrivateField(
        object owner,
        string name
    ) => owner
            .GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(owner)
        ?? throw new InvalidOperationException("The actual private receipt owner is absent: " + name);

    private sealed class SettlementCallback : DbCommandInterceptor
    {
        private readonly string _mode;
        private readonly string _outcome;

        internal SettlementCallback(
            string mode,
            string outcome
        )
        {
            _mode = mode;
            _outcome = outcome;
        }

        internal bool Armed { get; set; }
        internal int Calls { get; private set; }
        internal CancellationToken ReceivedToken { get; private set; }
        internal DbDataReader? Reader { get; init; }
        internal DbCommand? Replacement { get; init; }
        internal IOException Primary { get; } = new("The original Host callback failed.");
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        ) => Armed && Replacement is { } replacement
            ? replacement
            : result;

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result
        ) => Armed
            ? Complete(command, result)
            : result;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed)
            {
                cancellationToken.ThrowIfCancellationRequested();

                return result;
            }

            ReceivedToken = cancellationToken;
            Entered.TrySetResult();

            if (_mode is "pending")
            {
                // WHY: This adverse callback deliberately returns after cancellation. The
                // already issued result must drain so its reader cannot be lost by the adapter.
                await Release.Task;
            }

            return Complete(command, result);
        }

        private InterceptionResult<DbDataReader> Complete(
            DbCommand command,
            InterceptionResult<DbDataReader> result
        )
        {
            Calls++;

            if (_outcome is "failure")
            {
                throw Primary;
            }

            if (_outcome is "rewrite")
            {
                command.CommandText = "SELECT 2";
            }

            return Reader is { } reader
                ? InterceptionResult<DbDataReader>.SuppressWithResult(reader)
                : result;
        }
    }

    private sealed class RejectedCommand : DbCommand
    {
        private readonly Exception _cleanup;

        internal RejectedCommand(
            Exception cleanup
        )
        {
            _cleanup = cleanup;
        }

        internal int DisposeCount { get; private set; }

        [AllowNull]
        public override string CommandText { get; set; } = ExpectedSql;

        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; } = CommandType.Text;
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; }
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection => throw new InvalidOperationException();
        public override void Cancel() => throw new InvalidOperationException();
        public override void Prepare() => throw new InvalidOperationException();
        public override int ExecuteNonQuery() => throw new InvalidOperationException();
        public override object ExecuteScalar() => throw new InvalidOperationException();
        protected override DbParameter CreateDbParameter() => throw new InvalidOperationException();

        protected override DbDataReader ExecuteDbDataReader(
            CommandBehavior behavior
        ) => throw new InvalidOperationException();

        protected override void Dispose(
            bool disposing
        )
        {
            // WHY: Complete the framework lifecycle before injecting the fixture's independent
            // cleanup failure, so the original rejection still owns its exact later error object.
            base.Dispose(disposing);

            if (disposing)
            {
                DisposeCount++;

                throw _cleanup;
            }
        }
    }

    private sealed class CleanupReader : ForwardingDbDataReader
    {
        private readonly Exception _cleanup;

        internal CleanupReader(
            Exception cleanup
        ) : base(new DataTable().CreateDataReader())
        {
            _cleanup = cleanup;
        }

        internal int DisposeCount { get; private set; }
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async ValueTask DisposeReaderAsync()
        {
            DisposeCount++;
            Entered.TrySetResult();
            await Release.Task;
            await Inner.DisposeAsync();

            throw _cleanup;
        }
    }
}
