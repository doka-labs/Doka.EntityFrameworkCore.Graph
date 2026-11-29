namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks that fixture preparation cannot depend on its host-held conflict record.</summary>
public sealed class MySqlTestDeadlockTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the selected engine's shared server with a separately owned database.</summary>
    /// <param name="fixture">The existing owner of isolated native databases.</param>
    public MySqlTestDeadlockTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Preserves the genuine smaller-host deadlock even when preparation uses a full scan.</summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AbortHostAsync_FullScanPreparation_CannotWaitForTheHostConflictRecord(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await MySqlTestDeadlock.CreateRowsAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var preparation = new FullScanPreparation();
        await using var writer = database.CreateContext(interceptor: preparation);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        var writerThread = Assert.IsType<MySqlConnection>(writer.Database.GetDbConnection())
            .ServerThread;

        await using var observer = database.CreateContext();
        await observer.Database.OpenConnectionAsync(cancellationToken);
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Act
        var abort = MySqlTestDeadlock.AbortHostAsync(
            host,
            writer,

            // WHY: The deadlock operation awaits this Host dispatch before its result and the Host scope complete.
            // ReSharper disable once AccessToDisposedClosure
            async (sql, currentCancellationToken) =>
                _ = await host.Database.ExecuteSqlRawAsync(sql, currentCancellationToken),
            execution.Token);

        var prematureWait = ObservePreparationWaitAsync(
            observer,
            database.NativeLockObservationGate,
            writerThread,
            preparation,
            abort,
            cancellationToken);

        await Task.WhenAny(abort, prematureWait);

        if (prematureWait.IsCompleted
            && (!prematureWait.IsCompletedSuccessfully || await prematureWait))
        {
            // WHY: The native wait relationship, rather than elapsed CPU time, proves the faulty preparation.
            await execution.CancelAsync();
        }

        Exception? actualAbort = null;
        var unexpected = await Record.ExceptionAsync(async () => actualAbort = await abort);
        var waitedBeforeTheCycle = await prematureWait;

        // Assert
        Assert.False(waitedBeforeTheCycle, "Fixture preparation waited for its already locked host record.");
        Assert.Null(unexpected);
        Assert.Equal(
            1213,
            Assert.IsType<MySqlException>(actualAbort)
                .Number);

        Assert.False(await MySqlTestSessionFacts.ReadTransactionActiveAsync(host, cancellationToken));
    }

    /// <summary>Detects a real premature wait made by the current ballast command, independently of its text.</summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AbortHostAsync_LockedBallast_IsDetectedBeforeTheIntendedCycleAndReleased(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await MySqlTestDeadlock.CreateRowsAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await using var blocker = database.CreateContext();
        await using var blocking =
            await blocker.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await blocker.Database.ExecuteSqlRawAsync(
            "UPDATE `GraphTestDeadlockWeightRows` SET `Value`=4 WHERE `Id`=2",
            cancellationToken);

        var preparation = new FullScanPreparation();
        await using var writer = database.CreateContext(interceptor: preparation);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        var writerThread = Assert.IsType<MySqlConnection>(writer.Database.GetDbConnection())
            .ServerThread;

        await using var observer = database.CreateContext();
        await observer.Database.OpenConnectionAsync(cancellationToken);
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var detected = false;

        // Act
        var abort = MySqlTestDeadlock.AbortHostAsync(
            host,
            writer,

            // WHY: The deadlock operation awaits this Host dispatch before its result and the Host scope complete.
            // ReSharper disable once AccessToDisposedClosure
            async (sql, currentCancellationToken) =>
                _ = await host.Database.ExecuteSqlRawAsync(sql, currentCancellationToken),
            execution.Token);

        var observationFailure = await Record.ExceptionAsync(async () =>
            detected = await ObservePreparationWaitAsync(
                observer,
                database.NativeLockObservationGate,
                writerThread,
                preparation,
                abort,
                cancellationToken));

        var conflictDispatched = preparation.ConflictDispatched;
        await execution.CancelAsync();
        await blocking.RollbackAsync(CancellationToken.None);
        var failure = await Record.ExceptionAsync(async () => await abort);

        // Assert
        Assert.Null(observationFailure);
        Assert.True(detected);
        Assert.False(conflictDispatched);
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.True(abort.IsCompleted);
        Assert.Null(writer.Database.CurrentTransaction);
    }

    /// <summary>Releases the competitor and rejects a host dispatch that never creates a real native abort.</summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AbortHostAsync_MissingLockCycle_IsRejectedAfterReleasingTheCompetitor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await MySqlTestDeadlock.CreateRowsAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await using var writer = database.CreateContext();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await MySqlTestDeadlock.AbortHostAsync(
                host,
                writer,
                static (_, _) => Task.CompletedTask,
                cancellationToken));

        // Assert
        Assert.IsType<XunitException>(failure, exactMatch: false);
        Assert.Null(host.Database.CurrentTransaction);
        Assert.Null(writer.Database.CurrentTransaction);
    }

    private static async Task<bool> ObservePreparationWaitAsync(
        DbContext observer,
        SemaphoreSlim gate,
        int writerThread,
        FullScanPreparation preparation,
        Task execution,
        CancellationToken cancellationToken
    )
    {
        await using var command = observer
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = """
        SELECT 1 FROM information_schema.INNODB_TRX
        WHERE trx_mysql_thread_id = @thread AND trx_state = 'LOCK WAIT'
        """;

        var thread = command.CreateParameter();
        thread.ParameterName = "@thread";
        thread.Value = writerThread;
        command.Parameters.Add(thread);

        // WHY: ReadLockObservationAsync awaits this command read before the command owner can be disposed.
        // ReSharper disable once AccessToDisposedClosure
        Func<CancellationToken, Task<object?>> read = command.ExecuteScalarAsync;

        while (!execution.IsCompleted
            && !preparation.ConflictDispatched)
        {
            var waiting = await MySqlTestSessionFacts.ReadLockObservationAsync(gate, read, cancellationToken);

            // WHY: The conflict update is expected to wait. Only preparation waits prove a broken fixture.
            if (waiting is not null and not DBNull
                && !preparation.ConflictDispatched)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Exercises the legal full-scan plan without relying on cost estimates or machine load.</summary>
    private sealed class FullScanPreparation : DbCommandInterceptor
    {
        private int _conflictDispatched;

        internal bool ConflictDispatched => Volatile.Read(ref _conflictDispatched) != 0;

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("UPDATE `GraphTestDeadlockRows` SET", StringComparison.Ordinal))
            {
                // WHY: Publish the boundary before dispatch so the observer never cancels the intended cycle.
                Volatile.Write(ref _conflictDispatched, 1);
            }

            if (command.CommandText.StartsWith("UPDATE `GraphTestDeadlock", StringComparison.Ordinal))
            {
                command.CommandText = command.CommandText.Replace(
                    " SET ",
                    " IGNORE INDEX (`PRIMARY`) SET ",
                    StringComparison.Ordinal);
            }

            return ValueTask.FromResult(result);
        }
    }
}
