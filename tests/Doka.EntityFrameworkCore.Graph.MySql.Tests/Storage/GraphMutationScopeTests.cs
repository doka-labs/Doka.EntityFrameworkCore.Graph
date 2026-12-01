namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises actual native markers, host ownership and raw failure evidence without a graph writer.</summary>
public sealed partial class GraphMutationScopeTests
{
    private const string InsertOriginal = "INSERT INTO `MutationOriginal` (`Id`,`Value`) VALUES (2,20)";
    private const string InsertDerived = "INSERT INTO `MutationDerived` (`Id`,`Value`) VALUES (2,20)";
    private readonly GraphDatabaseFixture _fixture;

    public GraphMutationScopeTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> Interruptions
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    private async Task<NativeDatabase> CreateDatabaseAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var setup = database.CreateContext();
            await setup.Database.ExecuteSqlRawAsync(
                "CREATE TABLE `MutationSentinel` (`Id` BIGINT PRIMARY KEY, `Value` BIGINT NOT NULL) ENGINE=InnoDB",
                cancellationToken);

            await setup.Database.ExecuteSqlRawAsync(
                "CREATE TABLE `MutationOriginal` (`Id` BIGINT PRIMARY KEY, `Value` BIGINT NOT NULL) ENGINE=InnoDB",
                cancellationToken);

            await setup.Database.ExecuteSqlRawAsync(
                "CREATE TABLE `MutationDerived` (`Id` BIGINT PRIMARY KEY, `Value` BIGINT NOT NULL) ENGINE=InnoDB",
                cancellationToken);

            await setup.Database.ExecuteSqlRawAsync("INSERT INTO `MutationSentinel` VALUES (1,1)", cancellationToken);
            await setup.Database.ExecuteSqlRawAsync("INSERT INTO `MutationOriginal` VALUES (1,1)", cancellationToken);
            await setup.Database.ExecuteSqlRawAsync("INSERT INTO `MutationDerived` VALUES (1,1)", cancellationToken);

            return database;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup.CaptureAsync(database, primary);
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    private static Task<int> HostBeforeAsync(
        NativeContext context,
        CancellationToken cancellationToken
    ) => context.Database.ExecuteSqlRawAsync(
        "UPDATE `MutationSentinel` SET `Value`=11 WHERE `Id`=1",
        cancellationToken);

    /// <summary>Changes only this host session's database using its provider's identifier delimiter.</summary>
    private static Task<int> UseDatabaseAsync(
        NativeContext context,
        string database,
        CancellationToken cancellationToken
    )
    {
        // WHY: A database identifier cannot be passed as a SQL value parameter; use the native delimiter.
        var sql = $$"""
            USE {{
                context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(database)
            }}
            """;

        return context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
    }

    /// <summary>Controls only this native session's schema notifications, without changing its database.</summary>
    private static Task<int> SetSchemaTrackingAsync(
        NativeContext context,
        bool enabled,
        CancellationToken cancellationToken
    ) => context.Database.ExecuteSqlRawAsync(
        enabled
            ? "SET SESSION session_track_schema = ON"
            : "SET SESSION session_track_schema = OFF",
        cancellationToken);

    /// <summary>
    /// Restores the borrowed native session's route and setting before releasing its extra EF reference.
    /// </summary>
    private static async Task RestoreSchemaTrackingRouteAsync(
        NativeContext context,
        string database,
        long previousTracking
    )
    {
        // WHY: The extra reference retains this exact native session even after the Host abort.
        // Restoration must outlive operation cancellation and attempt each independently owned cleanup.
        Exception? failure = null;

        try
        {
            await UseDatabaseAsync(context, database, CancellationToken.None);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await SetSchemaTrackingAsync(context, previousTracking != 0, CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        try
        {
            await context.Database.CloseConnectionAsync();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
    }

    private static async Task<long> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        // WHY: Fresh observer contexts own no open reference. Balance this helper's reference even
        // when the host already owns an open transaction; the raw scalar helper does not open EF.
        await context.Database.OpenConnectionAsync(cancellationToken);
        Exception? failure = null;
        object? result = null;

        try
        {
            result = await GraphTemporaryWorksetTests.ScalarAsync(context, sql, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await context.Database.CloseConnectionAsync();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);

        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static async Task<(long Sentinel, long Originals, long Derived)> ReadRelationAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        var sentinel = await ScalarAsync(
            context,
            "SELECT `Value` FROM `MutationSentinel` WHERE `Id`=1",
            cancellationToken);

        var originals = await ScalarAsync(context, "SELECT COUNT(*) FROM `MutationOriginal`", cancellationToken);
        var derived = await ScalarAsync(context, "SELECT COUNT(*) FROM `MutationDerived`", cancellationToken);

        return (sentinel, originals, derived);
    }

    /// <summary>Advances only after actual INSERT completion, without a wall-clock speed assertion.</summary>
    private sealed class MutationClock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now;
        internal void Expire() => _now = 1;
    }

    /// <summary>Interrupts the operation after a real DML effect and before its forward post-check.</summary>
    private sealed class AfterMutation : DbCommandInterceptor
    {
        private readonly Action _interrupt;

        public AfterMutation(
            Action interrupt
        )
        {
            _interrupt = interrupt;
        }

        internal bool Triggered { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Triggered
                && command.CommandText == InsertOriginal)
            {
                Triggered = true;
                _interrupt();
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// Interrupts only after native release succeeds, while returning successful callback completion.
    /// </summary>
    private sealed class AfterMarkerRelease : DbTransactionInterceptor
    {
        private readonly Action _interrupt;

        public AfterMarkerRelease(
            Action interrupt
        )
        {
            _interrupt = interrupt;
        }

        internal bool Triggered { get; private set; }

        public override Task ReleasedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (!Triggered)
            {
                Triggered = true;
                _interrupt();
            }

            // WHY: The forward checkpoint must observe interruption after ReleaseSavepointAsync
            // returns normally and the scope records MarkerReleased; throwing here would be ambiguous release.
            return Task.CompletedTask;
        }
    }

    /// <summary>Holds an actual EF release callback until the test has inspected pending ownership.</summary>
    private sealed class MarkerBarrier : DbTransactionInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Reached => _reached.Task;
        internal void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult> ReleasingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            _reached.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken);

            return result;
        }
    }

    /// <summary>Fails only after a real open and then independently at that open's real close compensation.</summary>
    private sealed class OpenCancellationFaults : DbConnectionInterceptor
    {
        private readonly CancellationTokenSource _operation;

        private bool _failClose;

        public OpenCancellationFaults(
            CancellationTokenSource operation,
            bool failClose
        )
        {
            _operation = operation;
            _failClose = failClose;
            CloseFailure = new InvalidOperationException("Acquisition close failed.");
        }

        internal bool CanceledAfterOpen { get; private set; }
        internal int CloseAttempts { get; private set; }
        internal Exception CloseFailure { get; }

        public override Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!CanceledAfterOpen)
            {
                CanceledAfterOpen = true;
                _operation.Cancel();
            }

            return Task.CompletedTask;
        }

        public override ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            CloseAttempts++;

            if (_failClose)
            {
                _failClose = false;
                throw CloseFailure;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Changes the actual session database from the host's real connection-open callback.</summary>
    private sealed class RouteAtOpen : DbConnectionInterceptor
    {
        private readonly string _database;

        public RouteAtOpen(
            string database
        )
        {
            _database = database;
        }

        internal bool Changed { get; private set; }

        public override async Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (Changed)
            {
                return;
            }

            await using var command = connection.CreateCommand();

            // WHY: The fixture owns this generated identifier; production code never interpolates a host address.
            command.CommandText = $$"""USE `{{_database}}`""";
            await command.ExecuteNonQueryAsync(cancellationToken);
            Changed = true;
        }
    }

    /// <summary>Exercises EF's actual unsupported-savepoint contract over a real native transaction.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NoSavepointFactory : RelationalTransactionFactory
    {
        public NoSavepointFactory(
            RelationalTransactionFactoryDependencies dependencies
        )
            : base(dependencies) { }

        /// <inheritdoc />
        public override RelationalTransaction Create(
            IRelationalConnection connection,
            DbTransaction transaction,
            Guid transactionId,
            IDiagnosticsLogger<DbLoggerCategory.Database.Transaction> logger,
            bool transactionOwned
        ) => new NoSavepointTransaction(
            connection,
            transaction,
            transactionId,
            logger,
            transactionOwned,
            Dependencies.SqlGenerationHelper);
    }

    /// <summary>Preserves real native transaction/ownership behavior while declaring no local-marker support.</summary>
    private sealed class NoSavepointTransaction : RelationalTransaction
    {
        public NoSavepointTransaction(
            IRelationalConnection connection,
            DbTransaction transaction,
            Guid transactionId,
            IDiagnosticsLogger<DbLoggerCategory.Database.Transaction> logger,
            bool transactionOwned,
            ISqlGenerationHelper sql
        )
            : base(connection, transaction, transactionId, logger, transactionOwned, sql) { }

        public override bool SupportsSavepoints => false;
    }
}
