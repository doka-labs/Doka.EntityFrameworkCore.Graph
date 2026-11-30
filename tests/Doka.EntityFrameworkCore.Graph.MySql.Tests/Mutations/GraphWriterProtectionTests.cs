namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies native writer protection without publishing a production mutation protocol.</summary>
public sealed class GraphWriterProtectionTests
{
    private static readonly string[] s_expectedStringGraphIdPublicId = ["GraphId", "PublicId"];
    private readonly ITestOutputHelper _output;

    private readonly GraphDatabaseFixture _servers;

    /// <summary>Uses the existing isolated database fixture and records literal native observations.</summary>
    public GraphWriterProtectionTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Separates each isolation, locking clause and physical mutation into its own case.</summary>
    public static TheoryData<string, string, bool, bool> RowLocks
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Selected returns an indexable list; the index loop follows the loop rule for indexable
            // collections that are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var isolation in new[] { "RepeatableRead", "ReadCommitted" })
                {
                    foreach (var updateLock in new[] { false, true })
                    {
                        cases.Add(targets[index].Alias, isolation, updateLock, false);
                        cases.Add(targets[index].Alias, isolation, updateLock, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Runs the covering-secondary-index control in both relevant Host isolation profiles.</summary>
    public static TheoryData<string, string> IsolationProfiles
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Selected returns an indexable list; the index loop follows the loop rule for indexable
            // collections that are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, "RepeatableRead");
                cases.Add(targets[index].Alias, "ReadCommitted");
            }

            return cases;
        }
    }

    /// <summary>Separates both committed rule predicate directions and both barrier compatibility cases.</summary>
    public static TheoryData<string, bool> BooleanCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Selected returns an indexable list; the index loop follows the loop rule for indexable
            // collections that are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Proves retained clustered-row protection using unindexed writes and an orphan delete.</summary>
    [Theory]
    [MemberData(nameof(RowLocks))]
    public async Task ExecuteDeleteAsync_AdmittedPayloadProjection_ProtectsThePhysicalRowUntilHostEnd(
        string target,
        string isolation,
        bool updateLock,
        bool delete
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);

        // WHY: Tenant two's admitted node105 has no restrictive Rule/Edge FK that could mask DELETE protection.
        await using var host = fixture.CreateContext(tenant: 2);
        await using var writer = fixture.CreateContext(tenant: 2);
        await using var observer = fixture.CreateContext();
        var selected = Enum.Parse<IsolationLevel>(isolation);
        await OpenActorsAsync(host, writer, observer, selected, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(selected, cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        var admitted = await ReadMappedAsync(
            host,
            WriterReadBasisFixture.OtherTenantNodeId,
            updateLock
                ? WriterReadLock.Update
                : WriterReadLock.Share,
            cancellationToken);

        Task<int>? pending = null;
        WriterLockWaitObservation? wait;
        WriterSessionFacts? held;
        var hostEnded = false;
        int affected;
        using var observation = fixture.Probe.Observe();

        Exception? actFailure = null;

        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            pending = delete
                ? writer
                    .Nodes
                    .Where(row => row.StorageId == 105)
                    .ExecuteDeleteAsync(watchdog.Token)
                : writer
                    .Nodes
                    .Where(row => row.StorageId == 105)
                    .ExecuteUpdateAsync(
                        update => update
                            .SetProperty(row => row.Payload, "writer-after-release"),
                        watchdog.Token);

            wait = await WriterReadBasisFixture.WaitForLockAsync(
                observer,
                pending,
                writerFacts.ConnectionId,
                before.ConnectionId,
                watchdog.Token);

            held = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
            await holder.RollbackAsync(cancellationToken);
            hostEnded = true;
            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception failure)
        {
            actFailure = failure;

            throw;
        }
        finally
        {
            await ReleaseAndDrainAsync(holder, hostEnded, pending, actFailure);
        }

        var current = await fixture.ReadFreshNodeAsync(
            7,
            WriterReadBasisFixture.OtherTenantNodeId,
            cancellationToken);

        WriteEvidence(
            "clustered-row protection "
            + isolation
            + (updateLock
                ? " update-lock"
                : " share-lock")
            + (delete
                ? " delete"
                : " payload-update"),
            target,
            before,
            held,
            wait,
            fixture,
            host,
            writer,
            observer);

        // Assert
        Assert.Equal(
            "tenant-two-before",
            Assert.IsType<WriterReadRow>(admitted)
                .Payload);

        Assert.Equal(105, admitted.StorageId);
        Assert.Equal(1, affected);
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(held));
        AssertPhysicalWait(Assert.IsType<WriterLockWaitObservation>(wait), before, writerFacts, "WriterNodes");

        if (delete)
        {
            Assert.Null(current);
        }
        else
        {
            Assert.Equal(
                "writer-after-release",
                Assert.IsType<WriterReadRow>(current)
                    .Payload);
        }

        AssertReadersClosed(fixture, host, writer, observer);
    }

    /// <summary>Distinguishes an actual covering-secondary plan from a complete payload lock.</summary>
    [Theory]
    [MemberData(nameof(IsolationProfiles))]
    public async Task ExecuteUpdateAsync_CoveringSecondary_ShareControlRecordsItsActualClusteredWriteConflict(
        string target,
        string isolation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext(tenant: 2);
        await using var writer = fixture.CreateContext(tenant: 2);
        await using var observer = fixture.CreateContext();
        var selected = Enum.Parse<IsolationLevel>(isolation);
        await OpenActorsAsync(host, writer, observer, selected, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(selected, cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        var plan = await ExplainPointAsync(host, keyOnly: true, cancellationToken);
        var locator = await WriterReadBasisFixture.LockPhysicalKeyAsync(
            host,
            7,
            WriterReadBasisFixture.OtherTenantNodeId,
            WriterReadLock.Share,
            cancellationToken);

        var canonicalIndex = WriterReadBasisFixture
            .NodeMetadata(host)
            .GetIndexes()
            .Single(index =>
                index
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(s_expectedStringGraphIdPublicId))
            .GetDatabaseName()!;

        Task<int>? pending = null;
        WriterLockWaitObservation? wait;
        WriterSessionFacts? held;
        int affected;
        var hostEnded = false;
        using var observation = fixture.Probe.Observe();

        Exception? actFailure = null;

        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            pending = writer
                .Nodes
                .Where(row => row.StorageId == 105)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Payload, "covering-writer"),
                    watchdog.Token);

            wait = await ObserveCompletionOrWaitAsync(
                observer,
                pending,
                writerFacts.ConnectionId,
                before.ConnectionId,
                watchdog.Token);

            held = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);

            if (wait is null)
            {
                // WHY: Successful completion while H remains active is positive evidence, not a timeout-based guess.
                affected = await pending;
                await writerTransaction.CommitAsync(cancellationToken);
                await holder.RollbackAsync(cancellationToken);
                hostEnded = true;
            }
            else
            {
                await holder.RollbackAsync(cancellationToken);
                hostEnded = true;
                affected = await pending;
                await writerTransaction.CommitAsync(cancellationToken);
            }
        }
        catch (Exception failure)
        {
            actFailure = failure;

            throw;
        }
        finally
        {
            await ReleaseAndDrainAsync(holder, hostEnded, pending, actFailure);
        }

        WriteEvidence(
            "clustered-row protection covering " + isolation,
            target,
            before,
            held,
            wait,
            fixture,
            host,
            writer,
            observer);

        _output.WriteLine("covering plan=" + JsonSerializer.Serialize(plan));

        // Assert
        Assert.Equal(105, locator);
        Assert.Equal(1, affected);
        Assert.True(HasCoveringIndex(plan, canonicalIndex));
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(held));

        // WHY: All four pinned MariaDB patches allow this payload UPDATE under both tested isolations.
        // The key-only covering projection does not substitute for complete physical-row protection.
        Assert.Null(wait);

        AssertReadersClosed(fixture, host, writer, observer);
    }

    /// <summary>Proves MariaDB error 1020 or MySQL error 1213 destroys the complete Host unit and its
    /// savepoint.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadNativeNodeAsync_Snapshot_ConflictRollsBackTheHostSentinelAndCannotBeRecoveredBySavepoint(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(host, WriterSnapshotProfile.On, cancellationToken);
        if (!fixture.Database.Target.IsMariaDb)
        {
            await MySqlTestDeadlock.CreateRowsAsync(host, cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await host
            .Sentinels
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Value, "host-before-savepoint"),
                cancellationToken);

        await transaction.CreateSavepointAsync("graph_protection", cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var old = await ReadOrdinaryAsync(host, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);
        await using var writer = fixture.CreateContext();
        var changed = await writer
            .Nodes
            .Where(row => row.StorageId == 101)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Payload, "after")
                    .SetProperty(row => row.Version, 2L),
                cancellationToken);

        WriterReadRow? observed = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var primary = fixture.Database.Target.IsMariaDb
            ? await Record.ExceptionAsync(async () => observed = await WriterReadBasisFixture.ReadNativeNodeAsync(
                host,
                7,
                WriterReadBasisFixture.PrimaryNodeId,
                WriterReadLock.Share,
                cancellationToken))
            : await MySqlTestDeadlock.AbortHostAsync(
                host,
                writer,
                async (sql, callbackCancellationToken) =>
                {
                    await using var command = host
                        .Database
                        .GetDbConnection()
                        .CreateCommand();

                    command.Transaction = transaction.GetDbTransaction();
                    command.CommandText = sql;
                    host.RecordNative(command, "nonquery");
                    await command.ExecuteNonQueryAsync(callbackCancellationToken);
                },
                cancellationToken);

        var after = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var committedSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var savepointCleanup = await Record.ExceptionAsync(() =>
            transaction.RollbackToSavepointAsync("graph_protection", cancellationToken));

        var afterSavepointAttempt = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var hostCleanup = await Record.ExceptionAsync(() => transaction.RollbackAsync(cancellationToken));
        WriteEvidence(
            "snapshot full-abort",
            target,
            before,
            after,
            null,
            fixture,
            host,
            writer);

        WriteError("originating", primary);
        WriteError("savepoint-cleanup", savepointCleanup);
        WriteError("host-cleanup", hostCleanup);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(
            "before",
            Assert.IsType<WriterReadRow>(old)
                .Payload);

        Assert.Null(observed);
        var conflict = Assert.IsType<MySqlException>(primary);
        Assert.Equal(
            fixture.Database.Target.IsMariaDb
                ? 1020
                : 1213,
            conflict.Number);

        Assert.Equal(
            fixture.Database.Target.IsMariaDb
                ? "HY000"
                : "40001",
            conflict.SqlState);

        Assert.False(after.InTransaction);
        Assert.False(afterSavepointAttempt.InTransaction);
        Assert.Equal("committed-before", committedSentinel);
        var lostSavepoint = Assert.IsType<MySqlException>(savepointCleanup);
        Assert.Equal(1305, lostSavepoint.Number);
        Assert.Equal("42000", lostSavepoint.SqlState);
        Assert.Null(hostCleanup);
        Assert.Same(before.NativeTransaction, after.NativeTransaction);
        Assert.Equal(before.TransactionId, after.TransactionId);
        Assert.Equal(before.ConnectionId, after.ConnectionId);
        AssertReadersClosed(fixture, host, writer);
    }

    /// <summary>Separates statement-local1062 from full rollback and observes retained row locks.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteUpdateAsync_DuplicateStatement_IsSavepointRecoverableButRetainsTheAcquiredRowLock(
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

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        await host
            .Sentinels
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Value, "host-before-savepoint"),
                cancellationToken);

        await holder.CreateSavepointAsync("graph_local", cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        WriterReadRow? locked;
        WriterLockWaitObservation? wait;
        WriterSessionFacts? preserved;
        Exception? statementError;
        Exception? savepointError;
        string? ownFirst;
        string? ownSecond;
        Task<int>? pending = null;
        var hostEnded = false;
        int affected;
        using var observation = fixture.Probe.Observe();

        Exception? actFailure = null;

        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            await host
                .Sentinels
                .Where(row => row.Id == 2)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Value, "after-savepoint"),
                    cancellationToken);

            locked = await ReadMappedAsync(
                host,
                WriterReadBasisFixture.OtherTenantNodeId,
                WriterReadLock.Share,
                cancellationToken);

            statementError = await Record.ExceptionAsync(() => host.Database.ExecuteSqlInterpolatedAsync(

                // WHY: ExecuteSqlInterpolated sends this value as a SQL parameter, which the test exercises.
                // ReSharper disable once StringLiteralAsInterpolationArgument
                $"INSERT INTO `WriterSentinels` (`Id`,`Value`) VALUES ({1L},{"duplicate"})",
                cancellationToken));

            savepointError = await Record.ExceptionAsync(() =>
                holder.RollbackToSavepointAsync("graph_local", cancellationToken));

            preserved = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
            ownFirst = await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 1)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken);

            ownSecond = await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 2)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken);

            pending = writer
                .Nodes
                .Where(row => row.StorageId == 105)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Payload, "after-local-rollback"),
                    watchdog.Token);

            wait = await WriterReadBasisFixture.WaitForLockAsync(
                observer,
                pending,
                writerFacts.ConnectionId,
                before.ConnectionId,
                watchdog.Token);

            await holder.CommitAsync(cancellationToken);
            hostEnded = true;
            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception failure)
        {
            actFailure = failure;

            throw;
        }
        finally
        {
            await ReleaseAndDrainAsync(holder, hostEnded, pending, actFailure);
        }

        var committedFirst = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var committedSecond = await fixture.ReadFreshSentinelAsync(2, cancellationToken);
        WriteEvidence(
            "duplicate statement statement-local",
            target,
            before,
            preserved,
            wait,
            fixture,
            host,
            writer,
            observer);

        WriteError("originating", statementError);
        WriteError("savepoint-cleanup", savepointError);

        // Assert
        Assert.Equal(
            105,
            Assert.IsType<WriterReadRow>(locked)
                .StorageId);

        var duplicate = Assert.IsType<MySqlException>(statementError);
        Assert.Equal(1062, duplicate.Number);
        Assert.Equal("23000", duplicate.SqlState);
        Assert.Null(savepointError);
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(preserved));
        Assert.Equal("host-before-savepoint", ownFirst);
        Assert.Equal("barrier-before", ownSecond);
        Assert.Equal("host-before-savepoint", committedFirst);
        Assert.Equal("barrier-before", committedSecond);
        Assert.Equal(1, affected);
        AssertPhysicalWait(Assert.IsType<WriterLockWaitObservation>(wait), before, writerFacts, "WriterNodes");
        AssertReadersClosed(fixture, host, writer, observer);
    }

    /// <summary>Checks both rule-admission directions through ordinary and mapped RC statements.</summary>
    [Theory]
    [MemberData(nameof(BooleanCases))]
    public async Task BeginTransactionAsync_RcStatements_SeeNewCommittedNodeAndNestedRuleValues(
        string target,
        bool becomesEnabled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await using var writer = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            WriterSnapshotProfile.Default,
            cancellationToken,
            IsolationLevel.ReadCommitted);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var key = becomesEnabled
            ? WriterReadBasisFixture.SecondaryNodeId
            : WriterReadBasisFixture.PrimaryNodeId;

        var storage = becomesEnabled
            ? 102L
            : 101L;

        var rule = becomesEnabled
            ? 1002L
            : 1001L;

        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var initialNode = await ReadOrdinaryAsync(host, key, cancellationToken);
        var initialAdmission = await NestedRoot(host, key, locking: false)
            .AnyAsync(cancellationToken);

        using var observation = fixture.Probe.Observe();

        // Act
        await using (var change = await writer.Database.BeginTransactionAsync(cancellationToken))
        {
            await writer
                .Nodes
                .Where(row => row.StorageId == storage)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Payload, "RC-after")
                        .SetProperty(row => row.Version, 2L),
                    cancellationToken);

            await writer
                .Rules
                .Where(row => row.StorageId == rule)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Enabled, becomesEnabled),
                    cancellationToken);

            await change.CommitAsync(cancellationToken);
        }

        var ordinary = await ReadOrdinaryAsync(host, key, cancellationToken);
        var ordinaryAdmission = await NestedRoot(host, key, locking: false)
            .AnyAsync(cancellationToken);

        var currentAdmission = await NestedRoot(host, key, locking: true)
            .AnyAsync(cancellationToken);

        var after = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        await transaction.RollbackAsync(cancellationToken);
        WriteEvidence(
            "rule admission RC fresh " + becomesEnabled,
            target,
            before,
            after,
            null,
            fixture,
            host,
            writer);

        // Assert
        Assert.NotNull(initialNode);
        Assert.Equal(!becomesEnabled, initialAdmission);
        Assert.Equal(
            "RC-after",
            Assert.IsType<WriterReadRow>(ordinary)
                .Payload);

        Assert.Equal(2, ordinary.Version);
        Assert.Equal(becomesEnabled, ordinaryAdmission);
        Assert.Equal(becomesEnabled, currentAdmission);
        AssertHeldSession(before, after);
        Assert.Equal("READ-COMMITTED", after.SessionIsolation);
        AssertReadersClosed(fixture, host, writer);
    }

    /// <summary>Proves that a locked node does not protect independent Rules absence under RC.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InsertOrphanRuleAsync_RcNodeLock_DoesNotPreventACommittedRulePhantomBetweenStatements(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext(tenant: 2);
        await using var writer = fixture.CreateContext(tenant: 2);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            WriterSnapshotProfile.Default,
            cancellationToken,
            IsolationLevel.ReadCommitted);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var absent = AbsenceRoot(host, locking: true);
        var initiallyAdmitted = await absent.AnyAsync(cancellationToken);
        using var observation = fixture.Probe.Observe();

        using var watchdog = Watchdog(cancellationToken);

        // Act
        var changed = await InsertOrphanRuleAsync(writer, watchdog.Token);
        var held = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var repeated = await AbsenceRoot(host, locking: true)
            .AnyAsync(cancellationToken);

        await transaction.RollbackAsync(cancellationToken);
        WriteEvidence(
            "rule admission RC unprotected absence",
            target,
            before,
            held,
            null,
            fixture,
            host,
            writer);

        // Assert
        Assert.True(initiallyAdmitted);
        Assert.Equal(1, changed);
        Assert.False(repeated);
        AssertHeldSession(before, held);
        Assert.Equal("READ-COMMITTED", held.SessionIsolation);
        AssertReadersClosed(fixture, host, writer);
    }

    /// <summary>Observes implicit Serializable protection in a separate nested Rules query block.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteUpdateAsync_SerializableNestedExists_HoldsTheRuleAgainstALaterPayloadUpdate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await using var writer = fixture.CreateContext();
        await using var observer = fixture.CreateContext();
        await OpenActorsAsync(host, writer, observer, IsolationLevel.Serializable, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        var ordinary = await ReadOrdinaryAsync(host, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);
        var admitted = await NestedRoot(host, WriterReadBasisFixture.PrimaryNodeId, locking: false)
            .AnyAsync(cancellationToken);

        Task<int>? pending = null;
        WriterLockWaitObservation? wait;
        WriterSessionFacts? held;
        var hostEnded = false;
        int affected;
        using var observation = fixture.Probe.Observe();

        Exception? actFailure = null;

        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            pending = writer
                .Rules
                .Where(row => row.StorageId == 1001)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Payload, "serializable-after-release"),
                    watchdog.Token);

            wait = await WriterReadBasisFixture.WaitForLockAsync(
                observer,
                pending,
                writerFacts.ConnectionId,
                before.ConnectionId,
                watchdog.Token);

            held = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
            await holder.RollbackAsync(cancellationToken);
            hostEnded = true;
            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception failure)
        {
            actFailure = failure;

            throw;
        }
        finally
        {
            await ReleaseAndDrainAsync(holder, hostEnded, pending, actFailure);
        }

        WriteEvidence(
            "nested rule Serializable nested EXISTS",
            target,
            before,
            held,
            wait,
            fixture,
            host,
            writer,
            observer);

        // Assert
        Assert.Equal(
            "before",
            Assert.IsType<WriterReadRow>(ordinary)
                .Payload);

        Assert.True(admitted);
        Assert.Equal(1, affected);
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(held));
        Assert.Equal("SERIALIZABLE", held.SessionIsolation);
        AssertPhysicalWait(Assert.IsType<WriterLockWaitObservation>(wait), before, writerFacts, "WriterRules");
        AssertReadersClosed(fixture, host, writer, observer);
    }

    /// <summary>Observes real next-key/range protection for nested Rules NOT EXISTS.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InsertOrphanRuleAsync_SerializableNotexists_BlocksANewRuleUntilTheHostReleasesItsRange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext(tenant: 2);
        await using var writer = fixture.CreateContext(tenant: 2);
        await using var observer = fixture.CreateContext();
        await OpenActorsAsync(host, writer, observer, IsolationLevel.Serializable, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        var admitted = await AbsenceRoot(host, locking: false)
            .AnyAsync(cancellationToken);

        Task<int>? pending = null;
        WriterLockWaitObservation? wait;
        WriterSessionFacts? held;
        var hostEnded = false;
        int affected;
        using var observation = fixture.Probe.Observe();

        Exception? actFailure = null;

        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            pending = InsertOrphanRuleAsync(writer, watchdog.Token);
            wait = await WriterReadBasisFixture.WaitForLockAsync(
                observer,
                pending,
                writerFacts.ConnectionId,
                before.ConnectionId,
                watchdog.Token);

            held = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
            await holder.RollbackAsync(cancellationToken);
            hostEnded = true;
            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception failure)
        {
            actFailure = failure;

            throw;
        }
        finally
        {
            await ReleaseAndDrainAsync(holder, hostEnded, pending, actFailure);
        }

        WriteEvidence(
            "nested rule Serializable NOT EXISTS",
            target,
            before,
            held,
            wait,
            fixture,
            host,
            writer,
            observer);

        // Assert
        Assert.True(admitted);
        Assert.Equal(1, affected);
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(held));
        var native = Assert.IsType<WriterLockWaitObservation>(wait);
        AssertPhysicalWait(native, before, writerFacts, "WriterRules");

        // WHY: A supremum gap need not print a GAP suffix; a blocked new record proves the absence boundary.
        Assert.Equal("RECORD", native.Requested.Type);
        AssertReadersClosed(fixture, host, writer, observer);
    }

    /// <summary>Separates compatible barriers and exclusive contention while retaining an old RR view.</summary>
    [Theory]
    [MemberData(nameof(BooleanCases))]
    public async Task ReadBarrierAsync_BarrierLifetime_DoesNotRefreshOldRrAndSeparatesSharedFromExclusiveAccess(
        string target,
        bool exclusive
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

        await host
            .Sentinels
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Value, "host-barrier-pending"),
                cancellationToken);

        await holder.CreateSavepointAsync("graph_barrier", cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var old = await ReadOrdinaryAsync(host, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);

        await using (var change = await writer.Database.BeginTransactionAsync(cancellationToken))
        {
            await ReadBarrierAsync(writer, exclusive: false, cancellationToken);
            await writer
                .Nodes
                .Where(row => row.StorageId == 101)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Payload, "barrier-after")
                        .SetProperty(row => row.Version, 2L),
                    cancellationToken);

            await change.CommitAsync(cancellationToken);
        }

        await ReadBarrierAsync(host, exclusive: false, cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var writerFacts = await WriterReadBasisFixture.ReadSessionAsync(writer, cancellationToken);
        Task<string>? pending = null;
        WriterLockWaitObservation? wait = null;
        WriterSessionFacts? held;
        WriterReadRow? repeated;
        string? ownSentinel;
        string? barrier = null;
        var hostEnded = false;
        using var observation = fixture.Probe.Observe();

        Exception? actFailure = null;

        using var watchdog = Watchdog(cancellationToken);

        // Act
        try
        {
            pending = ReadBarrierAsync(writer, exclusive, watchdog.Token);

            if (exclusive)
            {
                wait = await WriterReadBasisFixture.WaitForLockAsync(
                    observer,
                    pending,
                    writerFacts.ConnectionId,
                    before.ConnectionId,
                    watchdog.Token);
            }
            else
            {
                barrier = await pending;
                await writerTransaction.CommitAsync(cancellationToken);
            }

            repeated = await ReadOrdinaryAsync(host, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);
            ownSentinel = await host
                .Sentinels
                .AsNoTracking()
                .Where(row => row.Id == 1)
                .Select(row => row.Value)
                .SingleAsync(cancellationToken);

            await holder.RollbackToSavepointAsync("graph_barrier", cancellationToken);
            held = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
            await holder.RollbackAsync(cancellationToken);
            hostEnded = true;

            if (exclusive)
            {
                barrier = await pending;
                await writerTransaction.CommitAsync(cancellationToken);
            }
        }
        catch (Exception failure)
        {
            actFailure = failure;

            throw;
        }
        finally
        {
            await ReleaseAndDrainAsync(holder, hostEnded, pending, actFailure);
        }

        var fresh = await fixture.ReadFreshNodeAsync(7, WriterReadBasisFixture.PrimaryNodeId, cancellationToken);
        WriteEvidence(
            "barrier barrier "
            + (exclusive
                ? "exclusive"
                : "shared"),
            target,
            before,
            held,
            wait,
            fixture,
            host,
            writer,
            observer);

        // Assert
        Assert.Equal(
            "before",
            Assert.IsType<WriterReadRow>(old)
                .Payload);

        Assert.Equal(old, repeated);
        Assert.Equal(
            "barrier-after",
            Assert.IsType<WriterReadRow>(fresh)
                .Payload);

        Assert.Equal("host-barrier-pending", ownSentinel);
        Assert.Equal("barrier-before", barrier);
        AssertHeldSession(before, Assert.IsType<WriterSessionFacts>(held));

        if (exclusive)
        {
            AssertPhysicalWait(
                Assert.IsType<WriterLockWaitObservation>(wait),
                before,
                writerFacts,
                "WriterSentinels");
        }
        else
        {
            Assert.Null(wait);
        }

        AssertReadersClosed(fixture, host, writer, observer);
    }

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

    /// <summary>Preserves the native origin when completed-holder rollback and native drain also fail.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReleaseAndDrainAsync_Cleanup_PreservesPrimaryNativeFaultAndIndependentReleaseAndDrainFailures(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await using var writer = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(host, WriterSnapshotProfile.Default, cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(writer, WriterSnapshotProfile.Default, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(cancellationToken);
        var primary = await Record.ExceptionAsync(() => host.Database.ExecuteSqlInterpolatedAsync(

            // WHY: ExecuteSqlInterpolated sends this value as a SQL parameter, which the test exercises.
            // ReSharper disable once StringLiteralAsInterpolationArgument
            $"INSERT INTO `WriterSentinels` (`Id`,`Value`) VALUES ({1L},{"duplicate"})",
            cancellationToken));

        var pending = writer.Database.ExecuteSqlRawAsync(
            "SELECT `Id` FROM `WriterProtectionMissing`",
            cancellationToken);

        var drain = await Record.ExceptionAsync(async () => await pending);

        // WHY: A completed native holder models an independently lost cleanup right, rather than a fake context.
        await holder.CommitAsync(cancellationToken);

        // Act
        var combined = await Record.ExceptionAsync(() =>
            ReleaseAndDrainAsync(holder, ended: false, pending, primary));

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(primary)
                .Number);

        Assert.Equal(
            1146,
            Assert.IsType<MySqlException>(drain)
                .Number);

        var failures = Assert.IsType<AggregateException>(combined)
            .InnerExceptions;

        Assert.Equal(3, failures.Count);
        Assert.Same(primary, failures[0]);
        Assert.IsType<InvalidOperationException>(failures[1]);
        Assert.Same(drain, failures[2]);
        AssertReadersClosed(fixture, host, writer);
    }

    /// <summary>Guards against duplicating the same native waiter failure as a new cleanup cause.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReleaseAndDrainAsync_DrainingTheSameFailedNativeWaiter_KeepsOneOriginatingCause(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        await using var writer = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(host, WriterSnapshotProfile.Default, cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(writer, WriterSnapshotProfile.Default, cancellationToken);
        await using var holder = await host.Database.BeginTransactionAsync(cancellationToken);
        var pending = writer.Database.ExecuteSqlInterpolatedAsync(

            // WHY: ExecuteSqlInterpolated sends this value as a SQL parameter, which the test exercises.
            // ReSharper disable once StringLiteralAsInterpolationArgument
            $"INSERT INTO `WriterSentinels` (`Id`,`Value`) VALUES ({1L},{"duplicate"})",
            cancellationToken);

        var original = await Record.ExceptionAsync(async () => await pending);

        // Act
        var cleanup = await Record.ExceptionAsync(() =>
            ReleaseAndDrainAsync(holder, ended: false, pending, original));

        var after = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(original)
                .Number);

        Assert.Null(cleanup);
        Assert.False(after.InTransaction);
        Assert.True(pending.IsFaulted);
        AssertReadersClosed(fixture, host, writer);
    }

    private static async Task<int> FailDuplicateAfterAsync(
        WriterReadBasisContext writer,
        Task start,
        CancellationToken cancellationToken
    )
    {
        await start.WaitAsync(cancellationToken);

        return await writer.Database.ExecuteSqlInterpolatedAsync(

            // WHY: ExecuteSqlInterpolated sends this value as a SQL parameter, which the test exercises.
            // ReSharper disable once StringLiteralAsInterpolationArgument
            $"INSERT INTO `WriterSentinels` (`Id`,`Value`) VALUES ({1L},{"duplicate"})",
            cancellationToken);
    }

    private static async Task<int> UpdateAfterAsync(
        WriterReadBasisContext writer,
        Task start,
        CancellationToken cancellationToken
    )
    {
        await start.WaitAsync(cancellationToken);

        return await writer
            .Nodes
            .Where(row => row.StorageId == 105)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Payload, "observer-failure-control"),
                cancellationToken);
    }

    private static Task<WriterReadRow?> ReadMappedAsync(
        WriterReadBasisContext context,
        Guid node,
        WriterReadLock locking,
        CancellationToken cancellationToken
    ) => WriterReadBasisFixture
        .ProjectNodes(
            WriterReadBasisFixture
                .CurrentRoot(context, 7, node, locking)
                .Where(row => row.Enabled))
        .SingleOrDefaultAsync(cancellationToken);

    private static Task<WriterReadRow?> ReadOrdinaryAsync(
        WriterReadBasisContext context,
        Guid node,
        CancellationToken cancellationToken
    ) => WriterReadBasisFixture
        .ProjectNodes(
            WriterReadBasisFixture
                .OrdinaryRoot(context, 7, node)
                .Where(row => row.Enabled))
        .SingleOrDefaultAsync(cancellationToken);

    private static IQueryable<WriterReadNode> NestedRoot(
        WriterReadBasisContext context,
        Guid node,
        bool locking
    )
    {
        var root = locking
            ? WriterReadBasisFixture.CurrentRoot(context, 7, node, WriterReadLock.Share)
            : WriterReadBasisFixture.OrdinaryRoot(context, 7, node);

        return root.Where(row => row.Enabled
            && context.Rules.Any(rule => rule.GraphId == row.GraphId
                && rule.NodeStorageId == row.StorageId
                && rule.Enabled));
    }

    private static IQueryable<WriterReadNode> AbsenceRoot(
        WriterReadBasisContext context,
        bool locking
    )
    {
        var root = locking
            ? WriterReadBasisFixture.CurrentRoot(
                context,
                7,
                WriterReadBasisFixture.OtherTenantNodeId,
                WriterReadLock.Share)
            : WriterReadBasisFixture.OrdinaryRoot(context, 7, WriterReadBasisFixture.OtherTenantNodeId);

        return root.Where(row => row.Enabled
            && !context.Rules.Any(rule => rule.GraphId == row.GraphId
                && rule.NodeStorageId == row.StorageId
                && rule.Enabled));
    }

    private static Task<int> InsertOrphanRuleAsync(
        WriterReadBasisContext context,
        CancellationToken cancellationToken
    ) => context.Database.ExecuteSqlInterpolatedAsync(
        $"""
        INSERT INTO `WriterRules` (`StorageId`,`GraphId`,`NodeStorageId`,`TenantId`,`Enabled`,`Deleted`,
            `Version`,`Payload`) VALUES ({2001L},{7L},{105L},{2L},{true},{false},{1L},{"inserted-rule"})
        """,
        cancellationToken);

    private static Task<string> ReadBarrierAsync(
        WriterReadBasisContext context,
        bool exclusive,
        CancellationToken cancellationToken
    )
    {
        // WHY: This is one fixed test-owned barrier, not an export or replacement of an EF source filter.
        var sql = $$"""
            SELECT `Id`,`Value`
            FROM `WriterSentinels`
            WHERE `Id`=@barrier{{(exclusive
                ? " FOR UPDATE"
                : " LOCK IN SHARE MODE")}}
            """;

        using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var metadata = context.Model.FindEntityType(typeof(WriterReadSentinel))!;
        var parameter = metadata.FindProperty(nameof(WriterReadSentinel.Id))!
            .GetRelationalTypeMapping()
            .CreateParameter(command, "barrier", 2L, false);

        return context
            .Sentinels
            .FromSqlRaw(sql, parameter)
            .AsNoTracking()
            .Select(row => row.Value)
            .SingleAsync(cancellationToken);
    }

    private static async Task OpenActorsAsync(
        WriterReadBasisContext host,
        WriterReadBasisContext writer,
        WriterReadBasisContext observer,
        IsolationLevel isolation,
        CancellationToken cancellationToken
    )
    {
        var hostSession = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            WriterSnapshotProfile.Default,
            cancellationToken,
            isolation);

        var writerSession = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            writer,
            WriterSnapshotProfile.Default,
            cancellationToken);

        var observerSession = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            observer,
            WriterSnapshotProfile.Default,
            cancellationToken);

        if (hostSession.Applied.ConnectionId == writerSession.Applied.ConnectionId
            || observerSession.Applied.ConnectionId == hostSession.Applied.ConnectionId
            || observerSession.Applied.ConnectionId == writerSession.Applied.ConnectionId)
        {
            throw new InvalidOperationException("The fixed native holder, writer and observer must be independent.");
        }
    }

    private static CancellationTokenSource Watchdog(
        CancellationToken cancellationToken
    )
    {
        // WHY: Only native wait rows prove contention; an optional configured watchdog detects broken schedules.
        return TestExecutionPolicy.CreateWatchdog(cancellationToken);
    }

    private static async Task ReleaseAndDrainAsync(
        IDbContextTransaction holder,
        bool ended,
        Task? pending,
        Exception? primary
    )
    {
        List<Exception>? cleanup = null;

        if (!ended)
        {
            try
            {
                await holder.RollbackAsync(CancellationToken.None);
            }
            catch (Exception failure)
            {
                cleanup = [failure];
            }
        }

        try
        {
            if (pending is not null)
            {
                // WHY: Ending H precedes draining W, and draining W precedes disposing its context/transaction.
                await pending;
            }
        }
        catch (Exception drain)
        {
            // WHY: Awaiting the same failed W task again does not create an independent cleanup fault.
            if (!ReferenceEquals(primary, drain))
            {
                cleanup ??= [];
                cleanup.Add(drain);
            }
        }

        if (cleanup is { Count: > 0 })
        {
            if (primary is not null)
            {
                cleanup.Insert(0, primary);
            }

            if (cleanup.Count == 1)
            {
                ExceptionDispatchInfo
                    .Capture(cleanup[0])
                    .Throw();
            }

            throw new AggregateException(cleanup);
        }
    }

    private static async Task<WriterLockWaitObservation?> ObserveCompletionOrWaitAsync(
        WriterReadBasisContext observer,
        Task pending,
        long waitingThread,
        long holdingThread,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<WriterLockWaitObservation?>>? readWait = null
    )
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (pending.IsCompleted)
            {
                await pending;

                return null;
            }

            // WHY: The optional awaited boundary lets native failure controls place an explicit handshake
            // around the same diagnostic operation; no separate observer task or fake context is introduced.
            var wait = readWait is null
                ? await WriterReadBasisFixture.ReadLockWaitAsync(
                    observer,
                    waitingThread,
                    holdingThread,
                    cancellationToken)
                : await readWait(cancellationToken);

            if (pending.IsCompleted)
            {
                await pending;

                return null;
            }

            if (wait is not null)
            {
                return wait;
            }

            // WHY: This paces diagnostics only; no observer IO/task can outlive this awaited iteration.
            await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken);
        }
    }

    private static void AssertHeldSession(
        WriterSessionFacts before,
        WriterSessionFacts after
    )
    {
        Assert.True(after.InTransaction);
        Assert.Equal(before.SessionIsolation, after.SessionIsolation);
        Assert.Equal(before.SnapshotIsolation, after.SnapshotIsolation);
        Assert.Equal(before.OptimizerSwitch, after.OptimizerSwitch);
        Assert.Equal(before.Autocommit, after.Autocommit);
        Assert.Equal(before.ConnectionId, after.ConnectionId);
        Assert.Equal(before.ContextRental, after.ContextRental);
        Assert.Equal(before.TransactionId, after.TransactionId);
        Assert.Same(before.NativeTransaction, after.NativeTransaction);
        Assert.Equal(0, after.TrackedEntries);
    }

    private static void AssertPhysicalWait(
        WriterLockWaitObservation wait,
        WriterSessionFacts host,
        WriterSessionFacts writer,
        string table
    )
    {
        Assert.Equal(writer.ConnectionId, wait.WaitingThreadId);
        Assert.Equal(host.ConnectionId, wait.BlockingThreadId);
        Assert.Equal("LOCK WAIT", wait.WaitingState);
        Assert.NotEqual(wait.WaitingTransactionId, wait.BlockingTransactionId);
        Assert.Contains(table, wait.Requested.Table, StringComparison.Ordinal);
        Assert.Contains(table, wait.Blocking.Table, StringComparison.Ordinal);
        Assert.StartsWith("X", wait.Requested.Mode, StringComparison.Ordinal);
    }

    private static void AssertReadersClosed(
        WriterReadBasisFixture fixture,
        params WriterReadBasisContext[] contexts
    )
    {
        Assert.Equal(0, fixture.Probe.OpenReaders);
        Assert.Equal(0, fixture.Probe.HostMaterializations);

        foreach (var context in contexts)
        {
            Assert.Equal(0, context.NativeOpenReaders);
            Assert.Empty(context.ChangeTracker.Entries());
        }
    }

    private static async Task<List<TraditionalIndexPlan>> ExplainPointAsync(
        WriterReadBasisContext context,
        bool keyOnly,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            {{MySqlExplainFacts.TraditionalPrefix(context)}}{{WriterReadBasisFixture.NodeSql(
                context,
                WriterReadLock.Share,
                keyOnly: keyOnly)}}
            """;

        foreach (var parameter in WriterReadBasisFixture.NodeParameters(
            context,
            7,
            WriterReadBasisFixture.OtherTenantNodeId))
        {
            command.Parameters.Add(parameter);
        }

        context.RecordNative(command, "reader");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var table = reader.GetOrdinal("table");
        var key = reader.GetOrdinal("key");
        var extra = reader.GetOrdinal("Extra");
        List<TraditionalIndexPlan> result = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(
                new TraditionalIndexPlan(
                    reader.IsDBNull(table)
                        ? null
                        : reader.GetString(table),
                    reader.IsDBNull(key)
                        ? null
                        : reader.GetString(key),
                    reader.IsDBNull(extra)
                        ? null
                        : reader.GetString(extra)));
        }

        Assert.False(await reader.NextResultAsync(cancellationToken));

        return result;
    }

    private static bool HasCoveringIndex(
        IReadOnlyList<TraditionalIndexPlan> plan,
        string expected
    )
    {
        // WHY: JSON schema 2 can reduce a const table to rows_fetched_before_execution and omit its index.
        // Explicit tabular EXPLAIN retains the native key and exact Using index covering receipt.
        return plan.Any(row => row.Table == "n"
            && row.Index == expected
            && row
                .Extra
                ?.Split(';', StringSplitOptions.TrimEntries)
                .Contains("Using index", StringComparer.Ordinal) is true);
    }

    private void WriteEvidence(
        string scenario,
        string target,
        WriterSessionFacts before,
        WriterSessionFacts? after,
        WriterLockWaitObservation? wait,
        WriterReadBasisFixture fixture,
        params WriterReadBasisContext[] contexts
    )
    {
        _output.WriteLine(scenario + "; target=" + target);
        _output.WriteLine("before=" + SessionEvidence(before));
        _output.WriteLine(
            "after="
            + (after is null
                ? "not-observed"
                : SessionEvidence(after)));

        _output.WriteLine("native-wait=" + JsonSerializer.Serialize(wait));

        var efCommands = fixture.Probe.Commands;

        // WHY: Read one captured EF command snapshot in its recorded order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var commandIndex = 0; commandIndex < efCommands.Count; commandIndex++)
        {
            var command = efCommands[commandIndex];
            _output.WriteLine("EF " + JsonSerializer.Serialize(command));
        }

        foreach (var context in contexts)
        {
            var nativeCommands = context.NativeCommands;

            // WHY: Read one captured ADO command snapshot for each context in recorded order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var commandIndex = 0; commandIndex < nativeCommands.Count; commandIndex++)
            {
                var command = nativeCommands[commandIndex];
                _output.WriteLine("ADO " + JsonSerializer.Serialize(command));
            }
        }
    }

    private void WriteError(
        string name,
        Exception? error
    ) => _output.WriteLine(
        name
        + "="
        + (error?.ToString() ?? "none")
        + "; nativeCode="
        + (error is MySqlException native
            ? native.Number.ToString(CultureInfo.InvariantCulture)
            : "none")
        + "; sqlState="
        + (error is MySqlException sql
            ? sql.SqlState
            : "none"));

    private static string SessionEvidence(
        WriterSessionFacts facts
    ) => JsonSerializer.Serialize(
        new
        {
            facts.Version,
            facts.SessionIsolation,
            facts.Autocommit,
            facts.SnapshotIsolation,
            facts.OptimizerSwitch,
            facts.InTransaction,
            facts.ConnectionId,
            facts.ContextRental,
            facts.TransactionId,
            facts.TrackedEntries,
        });

    private sealed record TraditionalIndexPlan(
        string? Table,
        string? Index,
        string? Extra
    );
}
