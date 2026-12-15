namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Keeps foreign Host failures distinct from the private native transaction-health observation.</summary>
public sealed class GraphNativeHealthFailureOriginTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeHealthFailureOriginTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets callback-origin cases for the selected actual native server families.</summary>
    public static TheoryData<string, string> Targets
    {
        get
        {
            var data = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, "executing");

                if (!target.IsMariaDb)
                {
                    data.Add(target.Alias, "error");
                }
            }

            return data;
        }
    }

    /// <summary>Cannot reinterpret a foreign 1305 thrown by Host callbacks as an inactive transaction.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadTransactionStateAsync_ForeignMissingSavepointError_KeepsItsOriginalCallbackIdentity(
        string target,
        string stage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var callback = new ForeignFailure(stage);
        await using var context = database.CreateContext(interceptor: callback);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(
            binding.Rental,
            execution,
            transaction,
            cancellationToken);

        await using var native = lease.NativeConnection.CreateCommand();
        native.Transaction = (MySqlTransaction)lease.NativeTransaction!;
        native.CommandText = "RELEASE SAVEPOINT `doka_foreign_missing_health_marker`";
        callback.Failure =
            (MySqlException)(await Record.ExceptionAsync(() => native.ExecuteNonQueryAsync(cancellationToken))
                ?? throw new InvalidOperationException("The independent missing-marker oracle returned no error."));

        if (stage == "error")
        {
            native.CommandText = "ROLLBACK";
            await native.ExecuteNonQueryAsync(cancellationToken);
        }

        callback.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(() => MySqlGraphRuntimeFacts
            .ReadTransactionStateAsync(lease, execution, cancellationToken)
            .AsTask());

        var fallbacksBeforeRecovery = callback.InactiveFallbacks;
        callback.Armed = false;
        var recovered = await MySqlGraphRuntimeFacts.ReadTransactionStateAsync(lease, execution, cancellationToken);

        // Assert
        Assert.Equal(1305, callback.Failure.Number);
        Assert.Same(callback.Failure, failure);
        Assert.Equal(0, fallbacksBeforeRecovery);
        Assert.True(callback.Thrown);
        Assert.Equal(stage != "error", recovered.Active);
        Assert.Equal(database.Name, recovered.Database);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private sealed class ForeignFailure : DbCommandInterceptor
    {
        private readonly string _stage;

        public ForeignFailure(
            string stage
        )
        {
            _stage = stage;
        }

        internal MySqlException Failure { get; set; } = null!;
        internal bool Armed { get; set; }
        internal bool Thrown { get; private set; }
        internal int InactiveFallbacks { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && command.CommandText.StartsWith(
                    "SELECT CASE WHEN @@autocommit = 1 THEN FALSE",
                    StringComparison.Ordinal))
            {
                InactiveFallbacks++;
            }

            if (Matches(command)
                && _stage == "executing")
            {
                Thrown = true;

                throw Failure;
            }

            return ValueTask.FromResult(result);
        }

        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command)
                && _stage == "error")
            {
                Thrown = true;

                return Task.FromException(Failure);
            }

            return Task.CompletedTask;
        }

        private bool Matches(
            DbCommand command
        ) => Armed
            && (command.CommandText.StartsWith("SAVEPOINT `doka_g_health_", StringComparison.Ordinal)
                || command.CommandText == "SELECT @@in_transaction, DATABASE()");
    }
}
