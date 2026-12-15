namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_ScalarCommandFailure_ClearsTheCursorAndUnpublishedRowReservations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        var interceptor = new ScalarReadFailure();
        await using var host = database.CreateContext(interceptor: interceptor);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            Source(host),
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        int? first;

        using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
        {
            first = rows?.Count;
        }

        interceptor.Armed = true;
        MySqlGraphRows<object?[]>? published = null;

        // Act
        var error = await Record.ExceptionAsync(async ()
            => published = await root.ReadAsync(execution, 1, cancellationToken));

        var afterFailure = execution.RetainedRecords;
        published?.Dispose();

        // WHY: Release root before the following parent proof/frame finalization (await frame.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompensateAsync(
            error ?? new InvalidOperationException("The scalar command unexpectedly succeeded."),
            cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, first); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, first);
        Assert.Same(interceptor.Failure, error);
        Assert.Equal(1, interceptor.Attempts);
        Assert.Null(published);
        Assert.Equal(0, afterFailure);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(facts.MarkerRolledBack);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_CancellationAfterTheActualScalarReader_OpensPublishesNoBatchAndReleasesOwnership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        var barrier = new ScalarReaderBarrier();
        await using var host = database.CreateContext(interceptor: barrier);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(watchdog.Token);
        var execution = new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 3 }, operation.Token);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            Source(host),
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        MySqlGraphRows<object?[]>? published = null;
        Exception? error;
        int opened;
        long? during;
        long? afterFailure;
        using var observation = database.Probe.Observe();

        // Act
        var pending = root
            .ReadAsync(execution, 1, operation.Token)
            .AsTask();

        try
        {
            await barrier.Reached.WaitAsync(watchdog.Token);
            opened = database.Probe.OpenReaders;
            during = execution.RetainedRecords;
            await operation.CancelAsync();
        }
        finally
        {
            // WHY: Return the already open reader to EF before draining cancellation; awaiting inside
            // the unreleased interceptor would create a cycle and prevent reader cleanup.
            barrier.Release();
            error = await Record.ExceptionAsync(async () => published = await pending);
            afterFailure = execution.RetainedRecords;
            published?.Dispose();

            // WHY: Release root before the following parent proof/frame finalization (await frame.CompensateAsync();
            // otherwise retained child ownership changes the tested completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
        }

        await frame.CompensateAsync(
            error ?? new InvalidOperationException("The interrupted read unexpectedly succeeded."),
            cancellationToken);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (Assert.Equal(1, opened);); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, opened);

        // WHY: The prepared query has released its metadata owner before native dispatch. The
        // real page is allocated after this callback; only the genuine cursor exists here.
        Assert.Equal(1L, Assert.IsType<long>(during));
        Assert.True(barrier.OrdinarySource);
        Assert.Equal(
            operation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Null(published);
        Assert.True(barrier.Reader!.IsClosed);
        Assert.Equal(0L, Assert.IsType<long>(afterFailure));
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(ScopedFootprints))]
    public async Task ReadAsync_OneRowScope_PagesRecordNativePlansAndActualLaterRowLockFootprints(
        string target,
        string profile,
        long competingId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenProfileAsync(host, false, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var holderId = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var writerId = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        using var observation = database.Probe.Observe();
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        Task<int>? pending = null;
        WriterLockWaitObservation? wait = null;
        NativeCommandObservation page;
        string plan;
        Guid? first = null;
        int count;
        long? retainedDuring;
        int affected;
        bool completedBeforeHostEnd;
        var hostEnded = false;
        Exception? actFailure = null;

        // Act
        try
        {
            using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
            {
                count = rows?.Count ?? 0;
                retainedDuring = execution.RetainedRecords;

                if (rows is { Count: > 0 })
                {
                    first = (Guid)root.Value(rows[0], source.Metadata.FindProperty(nameof(CurrentRow.PublicId))!)!;
                }
            }

            // WHY: Root is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
            await frame.CompleteAsync(cancellationToken);

            // WHY: The Act phase deliberately closes frame before page = database.Probe.Commands.Single(command =>
            // command.Sql.Contains( and the subsequent native-state/cleanup assertions; the using declaration remains
            // a failure-path owner if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            page = database.Probe.Commands.Single(command
                => command.Sql.Contains("CurrentNodes", StringComparison.Ordinal)
                && command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal)
                && command.Sql.Contains(") AS `wire`", StringComparison.Ordinal)
                && command.Sql.Contains("LIMIT", StringComparison.Ordinal));

            plan = await ExplainAsync(host, page, cancellationToken);
            pending = writer
                .Set<CurrentRow>()
                .IgnoreQueryFilters()
                .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == competingId)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.Payload, "footprint"), watchdog.Token);

            while (!pending.IsCompleted)
            {
                wait = await WriterReadBasisFixture.ReadLockWaitAsync(audit, writerId, holderId, watchdog.Token);

                if (wait is not null)
                {
                    break;
                }
            }

            completedBeforeHostEnd = pending.IsCompleted;
            await transaction.RollbackAsync(cancellationToken);
            hostEnded = true;
            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception failure)
        {
            actFailure = failure;

            if (!facts.GatesReleased)
            {
                facts.RecordPrimary(failure);
            }

            throw;
        }
        finally
        {
            // WHY: Root is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
            var failure = await GraphReadCleanup.CaptureAsync(frame, actFailure);

            if (!hostEnded)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (Exception cleanup)
                {
                    failure = GraphReadCleanup.Combine(failure, cleanup);
                }
            }

            if (pending is not null)
            {
                try
                {
                    // WHY: A failed observation still releases the holder before joining its competitor.
                    await pending;
                }
                catch (Exception cleanup)
                {
                    if (!ReferenceEquals(cleanup, actFailure))
                    {
                        failure = GraphReadCleanup.Combine(failure, cleanup);
                    }
                }
            }

            if (!ReferenceEquals(failure, actFailure))
            {
                GraphReadCleanup.Throw(failure);
            }
        }

        await using var independent = database.CreateContext();
        var current = await independent
            .Set<CurrentRow>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == competingId)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        _output.WriteLine("Native scoped SQL (client page size 1): " + page.Sql);
        _output.WriteLine("Native EXPLAIN estimates, not measured rows examined: " + plan);
        _output.WriteLine(
            "Profile="
            + profile
            + "; competitor="
            + competingId.ToString(CultureInfo.InvariantCulture)
            + "; completed before Host end="
            + completedBeforeHostEnd
            + "; observed native wait="
            + (wait is not null));

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(IdFor(1), first);
        Assert.Equal(3L, Assert.IsType<long>(retainedDuring));
        Assert.Contains("Payload", page.Sql, StringComparison.Ordinal);
        Assert.Contains("LIMIT", page.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.True(MySqlExplainFacts.HasNativeSelectPlan(plan));
        Assert.Contains("\"table_name\"", plan, StringComparison.Ordinal);
        Assert.Equal(wait is null, completedBeforeHostEnd);

        if (wait is not null)
        {
            // WHY: A factual wait outside the returned page demonstrates broader native protection;
            // it does not contradict or strengthen the separate client-owned row bound.
            Assert.Equal(holderId, wait.BlockingThreadId);
            Assert.Equal(writerId, wait.WaitingThreadId);
            Assert.Equal("LOCK WAIT", wait.WaitingState);
            Assert.Contains("CurrentNodes", wait.Blocking.Table, StringComparison.Ordinal);
        }

        Assert.Equal(1, affected);
        Assert.Equal("footprint", current);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
        Assert.Empty(facts.CleanupFailures);
        Assert.True(facts.CompletionValidated);
    }
}
