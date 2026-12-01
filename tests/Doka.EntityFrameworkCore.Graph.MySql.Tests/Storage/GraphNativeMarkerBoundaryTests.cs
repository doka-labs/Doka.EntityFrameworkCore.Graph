namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Proves native protection, marker order and final Host callback outcomes on real databases.</summary>
public sealed partial class GraphNativeMarkerBoundaryTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeMarkerBoundaryTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses every selected server with untouched and genuinely pre-enlisted Host transactions.</summary>
    public static TheoryData<string, bool> Participants
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Exercises final callback suppression, actual reader wrapping and native cleanup failures.</summary>
    public static TheoryData<string, string> Failures
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var mode in new[]
                    {
                        "suppress-read",
                        "throw-read",
                        "dispose-read",
                        "suppress-create",
                        "throw-creating",
                        "throw-created",
                        "rewrite-read",
                        "rewrite-initialized",
                    })
                {
                    cases.Add(targets[index].Alias, mode);
                }
            }

            return cases;
        }
    }

    /// <summary>Uses the actual Creating and Created callback suspension phases on every selected server.</summary>
    public static TheoryData<string, bool> Suspensions => Participants;

    private static async Task ProtectAsync(
        MySqlGraphMutationScope scope,
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        var completed = await ReadClosedAsync(scope, context, cancellationToken);
        await completed.CompleteAsync(cancellationToken);
    }

    private static async Task<MySqlGraphNativeProtectionRead> ReadClosedAsync(
        MySqlGraphMutationScope scope,
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The native instance table is not mapped.");

        var key = metadata.FindProperty(nameof(NativeGraphInstance.Id))
            ?? throw new InvalidOperationException("The actual native identity is absent.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());

        return await ReadClosedAsync(
            scope,
            table,
            new Dictionary<IProperty, object?> { [key] = 702L },
            cancellationToken);
    }

    private static async Task<MySqlGraphNativeProtectionRead> ReadClosedAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        MySqlGraphNativeProtectionRead? read = null;
        Exception? failure = null;

        try
        {
            read = await MySqlGraphNativeProtectionRead.OpenAsync(
                scope,
                table,
                null,
                values,
                "PRIMARY",
                MySqlGraphWriterLock.Update,
                cancellationToken);

            while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
            {
                scope.Execution.AcquireTransition();
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup.DisposeAsync(scope.Boundary, read, failure);
        GraphReadCleanup.Throw(failure);

        return read ?? throw new InvalidOperationException("The actual table reader was not created.");
    }

    private static async Task<long> ScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task<int> ExecuteAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private sealed class Suspended : DbTransactionInterceptor
    {
        private readonly bool _afterCreated;

        public Suspended(
            bool afterCreated
        )
        {
            _afterCreated = afterCreated;
        }

        internal TaskCompletionSource<bool> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult> CreatingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            if (!_afterCreated)
            {
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }

        /// <inheritdoc />
        public override async Task CreatedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (_afterCreated)
            {
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }
        }
    }

    private sealed class SuspendedTableFacts : DbCommandInterceptor
    {
        internal bool Armed { get; set; }

        internal TaskCompletionSource<bool> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed)
            {
                Armed = false;
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}
