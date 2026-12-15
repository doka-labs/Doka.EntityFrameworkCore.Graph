namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(FreshnessProfiles))]
    public async Task ReadAsync_ActualCurrentScalarRoots_ObserveExternalPayloadOrTheNativeSnapshotAbort(
        string target,
        string profile,
        bool snapshot
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await OpenProfileAsync(host, snapshot, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var old = await Query(host, profile)
            .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == 101)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        await using var writer = database.CreateContext();
        var affected = await Query(writer, profile)
            .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == 101)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Payload, "after"), cancellationToken);

        var source = Source(host);
        var unchangedRead = await OrdinaryPayload(host, source, IdFor(1))
            .SingleAsync(cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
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

        using var root = Address(frame, source, IdFor(1));
        string? current = null;
        var count = 0;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);

            count = rows?.Count ?? 0;

            if (rows is { Count: > 0 })
            {
                current = (string?)root.Value(rows[0], source.Metadata.FindProperty("Payload")!);
            }
        });

        // WHY: Release root before the following parent proof/frame finalization (if (error is not null)); otherwise
        // retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        if (error is not null)
        {
            await frame.CompensateAsync(error, cancellationToken);
        }
        else
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // WHY: The Act phase deliberately closes frame before Assert.Equal("before", old); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal("before", old);
        Assert.Equal("before", unchangedRead);
        Assert.Equal(1, affected);

        if (snapshot && database.Target.IsMariaDb)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(error)
                    .Number);

            Assert.False(facts.FinalTransactionActive);
            Assert.False(facts.MarkerRolledBack);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(1, count);
            Assert.Equal("after", current);
            Assert.Same(transaction, host.Database.CurrentTransaction);
        }

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task ReadAsync_ScopePages_PreserveGlobalSourceDiscriminatorAndCompleteCoordinateMeaning(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await OpenProfileAsync(host, false, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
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

        List<Guid> ids = [];
        List<byte> kinds = [];
        List<int> pageCounts = [];
        List<string?> payloads = [];
        using var observation = database.Probe.Observe();

        // Act
        while (true)
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);

            if (rows is null)
            {
                break;
            }

            pageCounts.Add(rows.Count);

            if (rows.Count == 0)
            {
                break;
            }

            var values = rows[0];
            var parts = root.Components(source.Key!, values);
            kinds.Add((byte)parts[0]!);
            ids.Add((Guid)parts[1]!);
            payloads.Add((string?)root.Value(values, source.Metadata.FindProperty("Payload")!));
        }

        // WHY: Release root before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(new[] { IdFor(1), IdFor(2) }, ids); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(new[] { IdFor(1), IdFor(2) }, ids);

        // WHY: These are binary test values spelled as bytes, not text.
        // ReSharper disable once UseUtf8StringLiteral
        Assert.Equal(new[] { (byte)0, (byte)0 }, kinds);
        Assert.Equal(s_expectedInt11, pageCounts);
        Assert.Equal(s_expectedStringBeforeSecond, payloads);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(" > @after", StringComparison.Ordinal));

        Assert.Contains(database.Probe.Commands, command => command.Sql.Contains("Payload", StringComparison.Ordinal));
        Assert.DoesNotContain(database.Probe.Commands, command => command.Kind == "nonquery");
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(Locks))]
    public async Task ReadAsync_FullScalarProjection_RetainsNoncoveredUpdateAndDeleteProtectionUntilHostEnd(
        string target,
        bool updateLock,
        bool delete
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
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
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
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
        using var root = Address(frame, source, IdFor(1), updateLock);
        Task<int>? pending = null;
        WriterLockWaitObservation? wait;
        var hostEnded = false;
        string? payload = null;
        int count;
        int affected;
        Exception? actFailure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
            {
                count = rows?.Count ?? 0;

                if (rows is { Count: > 0 })
                {
                    payload = (string?)root.Value(rows[0], source.Metadata.FindProperty("Payload")!);
                }
            }

            // WHY: Release root before the following parent proof/frame finalization (await
            // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
            await frame.CompleteAsync(cancellationToken);

            // WHY: The Act phase deliberately closes frame before var selected = Query(writer, "flat") and the
            // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the
            // Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            var selected = Query(writer, "flat")
                .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == 101);

            pending = delete
                ? selected.ExecuteDeleteAsync(watchdog.Token)
                : selected.ExecuteUpdateAsync(
                    update => update.SetProperty(row => row.Payload, "writer"),
                    watchdog.Token);

            wait = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, writerId, holderId, watchdog.Token);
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
            // WHY: The Act phase deliberately closes root before var failure = await
            // GraphReadCleanup.CaptureAsync(frame, actFailure); and the subsequent native-state/cleanup assertions;
            // the using declaration remains a failure-path owner if the Act phase throws.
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
                    // WHY: Release the holder before draining its competitor, preserving independent
                    // cleanup failures through the existing aggregation authority rather than hiding them.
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

        await using var observer = database.CreateContext();
        var current = await Query(observer, "flat")
            .Where(row => row.StorageId == 101 && row.Tenant == 1 && row.Graph == 7)
            .Select(row => row.Payload)
            .SingleOrDefaultAsync(cancellationToken);

        // Assert
        Assert.Equal("before", payload);
        Assert.Equal(1, count);
        var blocked = Assert.IsType<WriterLockWaitObservation>(wait);
        Assert.Equal(holderId, blocked.BlockingThreadId);
        Assert.Equal(writerId, blocked.WaitingThreadId);
        Assert.Equal("LOCK WAIT", blocked.WaitingState);
        Assert.Contains("CurrentNodes", blocked.Blocking.Table, StringComparison.Ordinal);
        Assert.True(facts.GatesReleased);
        Assert.True(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(1, affected);
        Assert.Equal(
            delete
                ? null
                : "writer",
            current);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }
}
