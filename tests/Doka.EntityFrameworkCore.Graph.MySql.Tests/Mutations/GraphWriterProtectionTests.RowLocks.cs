namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterProtectionTests
{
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
                update => update.SetProperty(row => row.Payload, "observer-failure-control"),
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
            && context.Rules.All(rule => rule.GraphId != row.GraphId
                || rule.NodeStorageId != row.StorageId
                || !rule.Enabled));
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
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task<WriterLockWaitObservation?>>? readWait = null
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
}
