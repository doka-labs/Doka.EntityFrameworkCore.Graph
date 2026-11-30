namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises cleanup failures on real readers at the five native workset observation boundaries.</summary>
public sealed class GraphWorksetReaderCleanupTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the existing isolated native database owner.</summary>
    public GraphWorksetReaderCleanupTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Combines each productive reader with independent observation and cleanup failures.</summary>
    public static TheoryData<string, string, string> ObservationFailures
    {
        get
        {
            var cases = new TheoryData<string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var stage in new[]
                    {
                        "indexes",
                        "owner",
                        "width",
                        "warnings",
                        "visited",
                    })
                {
                    cases.Add(target.Alias, stage, "read");
                    cases.Add(target.Alias, stage, "cancel");
                    cases.Add(target.Alias, stage, "cleanup");

                    if (stage is "width" or "warnings" or "visited")
                    {
                        cases.Add(target.Alias, stage, "empty");
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises the existing temporary-workset abort boundary after a warning proof fails.</summary>
    public static TheoryData<string, string> WarningFailures
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "read");
                cases.Add(target.Alias, "cancel");
                cases.Add(target.Alias, "cleanup");
            }

            return cases;
        }
    }

    /// <summary>Preserves ordered failures, closes the actual reader and rejects pre-qualification writes.</summary>
    [Theory]
    [MemberData(nameof(ObservationFailures))]
    public async Task CreateAsync_NativeObservations_PreserveBodyAndCleanupFailuresWithoutRetainingTheReader(
        string target,
        string stage,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var installed = stage is "indexes" or "owner";
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? NativeGraphDefinitions.ConfigureInstalledComposite
                : NativeGraphDefinitions.ConfigureComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var primary = ReadFailure(schedule);
        var cleanup = new InvalidOperationException("Independent native workset reader cleanup failure.");
        var interceptor = new WorksetReaderFault(stage, primary, cleanup, schedule == "empty");
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = stage == "visited"
                    ? 5
                    : 1000,
            },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(graph.Binding, execution, true, cancellationToken);
        GraphWorkset<NativeNodeKey>? workset = null;

        if (stage is "warnings" or "visited")
        {
            workset = await MySqlGraphTemporaryWorkset<NativeNodeKey>.CreateAsync(
                session,
                GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
                cancellationToken);

            if (stage == "visited")
            {
                // WHY: Three retained rows leave no capacity for staging and select the real existence proof.
                await workset.SeedAsync(new NativeNodeKey(1, "a"), cancellationToken);
            }
        }

        using var observation = database.Probe.Observe();
        interceptor.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            switch (stage)
            {
                case "indexes" or "owner":
                    workset = await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
                        session,
                        GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
                        cancellationToken);

                    break;
                case "width":
                    workset = await MySqlGraphTemporaryWorkset<NativeNodeKey>.CreateAsync(
                        session,
                        GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
                        cancellationToken);

                    break;
                case "warnings":
                    await workset!.SeedAsync(new NativeNodeKey(1, "a"), cancellationToken);

                    break;
                case "visited":
                    await workset!.AddNextBatchAsync(new NativeNodeKey[] { new(1, "a") }, cancellationToken);

                    break;
                default:
                    throw new InvalidOperationException("Unknown native workset observation stage.");
            }
        });

        var operationCommands = database.Probe.Commands.ToArray();
        var reuse = stage == "warnings"
            ? await Record.ExceptionAsync(async () =>
                await workset!.SeedAsync(new NativeNodeKey(2, "b"), cancellationToken))
            : null;

        var disposal = workset is null
            ? null
            : await Record.ExceptionAsync(async () => await workset.DisposeAsync());

        var live = await ScalarAsync(context, "SELECT 1", cancellationToken);

        // Assert
        AssertObservation(error, primary, cleanup, stage, schedule);
        var reader = Assert.IsType<WorksetFaultReader>(interceptor.Reader);
        Assert.True(reader.NativeReadStarted);
        Assert.True(reader.InnerDisposed);
        Assert.Equal(1, reader.DisposalCount);
        Assert.Null(disposal);
        Assert.Equal(1, live);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        if (stage is "indexes" or "owner" or "width")
        {
            Assert.Null(workset);
            Assert.DoesNotContain(
                operationCommands,
                command =>
                    command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal)
                    || command.Sql.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal));
        }

        if (stage == "warnings")
        {
            Assert.Equal(
                GraphQueryFailureReason.InvalidRequest,
                Assert.IsType<GraphQueryException>(reuse)
                    .Reason);

            Assert.Single(
                operationCommands,
                command =>
                    command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));

            var native = Assert.IsType<MySqlGraphWorkset<NativeNodeKey>>(workset, exactMatch: false);
            Assert.False(native.RequiresHostAbort);
            Assert.False(native.RequiresSessionDiscard);
        }
    }

    /// <summary>Requires host rollback and physical session disposal when actual temporary cleanup also
    /// fails.</summary>
    [Theory]
    [MemberData(nameof(WarningFailures))]
    public async Task SeedAsync_PostDmlWarningFailure_PreservesTheExistingAbortAndSessionDiscardBoundary(
        string target,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var primary = ReadFailure(schedule);
        var cleanup = new InvalidOperationException("Independent native warning reader cleanup failure.");
        var interceptor = new WorksetReaderFault("warnings", primary, cleanup, false);
        await using var context = database.CreateContext(interceptor: interceptor);
        var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var session = await MySqlGraphSession.OpenAsync(graph.Binding, execution, true, cancellationToken);
        var workset = await MySqlGraphTemporaryWorkset<NativeNodeKey>.CreateAsync(
            session,
            GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
            cancellationToken);

        var native = (MySqlGraphWorkset<NativeNodeKey>)workset;
        var originalThread = ((MySqlConnection)context.Database.GetDbConnection()).ServerThread;
        using var observation = database.Probe.Observe();
        interceptor.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await workset.SeedAsync(new NativeNodeKey(1, "a"), cancellationToken));

        var rowsBeforeCleanup = await ScalarAsync(
            context,
            $$"""SELECT COUNT(*) FROM {{native.VisitedTable}}""",
            cancellationToken);

        interceptor.FailDrops = true;
        var disposal = await Record.ExceptionAsync(async () => await workset.DisposeAsync());
        var reuse = await Record.ExceptionAsync(async () =>
            await workset.SeedAsync(new NativeNodeKey(2, "b"), cancellationToken));

        await session.DisposeAsync();
        await transaction.RollbackAsync(cancellationToken);
        await transaction.DisposeAsync();
        await context.Database.CloseConnectionAsync();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var replacementThread = ((MySqlConnection)context.Database.GetDbConnection()).ServerThread;
        var gone = await Record.ExceptionAsync(async () =>
            await ScalarAsync(context, $$"""SELECT COUNT(*) FROM {{native.VisitedTable}}""", cancellationToken));

        // Assert
        AssertObservation(error, primary, cleanup, "warnings", schedule);
        Assert.Equal(1, rowsBeforeCleanup);
        Assert.True(interceptor.Reader!.InnerDisposed);
        Assert.True(native.RequiresHostAbort);
        Assert.True(native.RequiresSessionDiscard);
        var failures = Assert
            .IsType<AggregateException>(disposal)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(failures, failure => ReferenceEquals(failure, interceptor.DropFailure));
        Assert.Contains(
            failures,
            failure => failure is GraphQueryException
                {
                    Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
                }
                && failure.Data["RequiresHostAbort"] is true
                && failure.Data["RequiresSessionDiscard"] is true);

        Assert.IsType<ObjectDisposedException>(reuse);
        Assert.NotEqual(originalThread, replacementThread);
        Assert.Equal(
            1146,
            Assert.IsType<MySqlException>(gone)
                .Number);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Keeps cancellation identity independent from the real test's cleanup token.</summary>
    private static Exception? ReadFailure(
        string schedule
    ) => schedule switch
    {
        "read" => new InvalidOperationException("Original native workset read failure."),
        "cancel" => new OperationCanceledException(
            "Original native workset cancellation.",
            new CancellationToken(true)),
        "cleanup" or "empty" => null,
        _ => throw new InvalidOperationException("Unknown native workset reader failure schedule."),
    };

    /// <summary>Checks the public observation aggregate in original failure order without flattening it.</summary>
    private static void AssertObservation(
        Exception? actual,
        Exception? primary,
        Exception cleanup,
        string stage,
        string schedule
    )
    {
        if (schedule == "cleanup")
        {
            Assert.Same(cleanup, actual);

            return;
        }

        var failures = Assert.IsType<AggregateException>(actual)
            .InnerExceptions;

        Assert.Equal(2, failures.Count);
        Assert.Same(cleanup, failures[1]);

        if (primary is not null)
        {
            Assert.Same(primary, failures[0]);

            return;
        }

        if (stage == "width")
        {
            var qualification = Assert.IsType<GraphQueryException>(failures[0]);
            Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, qualification.Reason);
            Assert.Equal(
                "The native character set did not provide a finite indexed character width.",
                qualification.Message);

            return;
        }

        Assert.Equal(
            stage == "warnings"
                ? "A native workset command returned warnings or no warning proof."
                : "The native visited-existence proof returned no scalar row.",
            Assert.IsType<InvalidOperationException>(failures[0])
                .Message);
    }

    /// <summary>Uses the unchanged native host transaction to prove that the underlying reader was released.</summary>
    private static async Task<int> ScalarAsync(
        NativeContext context,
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
        var result = await command.ExecuteScalarAsync(cancellationToken);

        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    /// <summary>Arms only after setup and wraps the real reader produced by the selected productive command.</summary>
    private sealed class WorksetReaderFault
        : DbCommandInterceptor
    {
        private readonly Exception _cleanup;
        private readonly bool _empty;
        private readonly Exception? _primary;
        private readonly string _stage;

        public WorksetReaderFault(
            string stage,
            Exception? primary,
            Exception cleanup,
            bool empty
        )
        {
            _stage = stage;
            _primary = primary;
            _cleanup = cleanup;
            _empty = empty;
        }

        internal bool Armed { get; set; }
        internal bool FailDrops { get; set; }
        internal WorksetFaultReader? Reader { get; private set; }
        internal Exception DropFailure { get; } = new InvalidOperationException("Independent temporary DROP failure.");

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            var selected = _stage switch
            {
                "indexes" => command.CommandText.StartsWith(
                    "SELECT INDEX_NAME, SEQ_IN_INDEX, COLUMN_NAME,",
                    StringComparison.Ordinal),
                "owner" => command.CommandText.StartsWith(
                    "SELECT CONSTRAINT_NAME, ORDINAL_POSITION, COLUMN_NAME,",
                    StringComparison.Ordinal),
                "width" => command.CommandText.StartsWith(
                        "SELECT cs.MAXLEN FROM information_schema.COLUMNS",
                        StringComparison.Ordinal)
                    || command.CommandText.StartsWith(
                        "SELECT MAXLEN FROM information_schema.CHARACTER_SETS",
                        StringComparison.Ordinal),
                "warnings" => command.CommandText == "SHOW COUNT(*) WARNINGS",
                "visited" => command.CommandText.StartsWith(
                    "SELECT NOT EXISTS (SELECT 1 FROM (",
                    StringComparison.Ordinal),
                _ => false,
            };

            if (Armed
                && Reader is null
                && selected)
            {
                Reader = new WorksetFaultReader(result, _primary, _cleanup, _empty);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (FailDrops && command.CommandText.StartsWith("DROP TEMPORARY TABLE ", StringComparison.Ordinal))
            {
                throw DropFailure;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Retains the actual native reader and releases it before independently failing cleanup.</summary>
    private sealed class WorksetFaultReader
        : ForwardingDbDataReader
    {
        private readonly Exception _cleanup;
        private readonly bool _empty;
        private readonly Exception? _primary;

        public WorksetFaultReader(
            DbDataReader inner,
            Exception? primary,
            Exception cleanup,
            bool empty
        )
            : base(inner)
        {
            _primary = primary;
            _cleanup = cleanup;
            _empty = empty;
        }

        internal bool NativeReadStarted { get; private set; }
        internal bool InnerDisposed { get; private set; }
        internal int DisposalCount { get; private set; }

        /// <inheritdoc />
        public override int Depth => Inner.Depth;

        /// <inheritdoc />
        public override int FieldCount => Inner.FieldCount;

        /// <inheritdoc />
        public override bool HasRows => Inner.HasRows;

        /// <inheritdoc />
        public override bool IsClosed => Inner.IsClosed;

        /// <inheritdoc />
        public override int RecordsAffected => Inner.RecordsAffected;

        /// <inheritdoc />
        public override object this[
            int ordinal
        ] => Inner[ordinal];

        /// <inheritdoc />
        public override object this[
            string name
        ] => Inner[name];

        /// <inheritdoc />
        public override bool GetBoolean(
            int ordinal
        ) => Inner.GetBoolean(ordinal);

        /// <inheritdoc />
        public override byte GetByte(
            int ordinal
        ) => Inner.GetByte(ordinal);

        /// <inheritdoc />
        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int start,
            int length
        ) => Inner.GetBytes(ordinal, offset, buffer, start, length);

        /// <inheritdoc />
        public override char GetChar(
            int ordinal
        ) => Inner.GetChar(ordinal);

        /// <inheritdoc />
        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int start,
            int length
        ) => Inner.GetChars(ordinal, offset, buffer, start, length);

        /// <inheritdoc />
        public override string GetDataTypeName(
            int ordinal
        ) => Inner.GetDataTypeName(ordinal);

        /// <inheritdoc />
        public override DateTime GetDateTime(
            int ordinal
        ) => Inner.GetDateTime(ordinal);

        /// <inheritdoc />
        public override decimal GetDecimal(
            int ordinal
        ) => Inner.GetDecimal(ordinal);

        /// <inheritdoc />
        public override double GetDouble(
            int ordinal
        ) => Inner.GetDouble(ordinal);

        /// <inheritdoc />
        public override IEnumerator GetEnumerator() => ((IEnumerable)Inner).GetEnumerator();

        /// <inheritdoc />
        public override Type GetFieldType(
            int ordinal
        ) => Inner.GetFieldType(ordinal);

        /// <inheritdoc />
        public override float GetFloat(
            int ordinal
        ) => Inner.GetFloat(ordinal);

        /// <inheritdoc />
        public override Guid GetGuid(
            int ordinal
        ) => Inner.GetGuid(ordinal);

        /// <inheritdoc />
        public override short GetInt16(
            int ordinal
        ) => Inner.GetInt16(ordinal);

        /// <inheritdoc />
        public override int GetInt32(
            int ordinal
        ) => Inner.GetInt32(ordinal);

        /// <inheritdoc />
        public override long GetInt64(
            int ordinal
        ) => Inner.GetInt64(ordinal);

        /// <inheritdoc />
        public override string GetName(
            int ordinal
        ) => Inner.GetName(ordinal);

        /// <inheritdoc />
        public override int GetOrdinal(
            string name
        ) => Inner.GetOrdinal(name);

        /// <inheritdoc />
        public override string GetString(
            int ordinal
        ) => Inner.GetString(ordinal);

        /// <inheritdoc />
        public override object GetValue(
            int ordinal
        ) => Inner.GetValue(ordinal);

        /// <inheritdoc />
        public override int GetValues(
            object[] values
        ) => Inner.GetValues(values);

        /// <inheritdoc />
        public override bool IsDBNull(
            int ordinal
        ) => Inner.IsDBNull(ordinal);

        /// <inheritdoc />
        public override bool NextResult() => Inner.NextResult();

        /// <inheritdoc />
        public override Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        ) => Inner.NextResultAsync(cancellationToken);

        /// <inheritdoc />
        public override DataTable? GetSchemaTable() => Inner.GetSchemaTable();

        /// <inheritdoc />
        protected override void CloseReader() => Inner.Close();

        /// <inheritdoc />
        protected override Task CloseReaderAsync() => Inner.CloseAsync();

        /// <inheritdoc />
        public override bool Read() => throw new InvalidOperationException(
            "The native workset must read asynchronously.");

        /// <inheritdoc />
        public override async Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            var available = await Inner.ReadAsync(cancellationToken);
            NativeReadStarted = true;

            if (_primary is not null)
            {
                throw _primary;
            }

            return !_empty && available;
        }

        /// <inheritdoc />
        protected override async ValueTask DisposeReaderAsync()
        {
            DisposalCount++;

            // WHY: The independent test failure must not leak the real reader or prevent native liveness checks.
            await Inner.DisposeAsync();
            InnerDisposed = true;

            throw _cleanup;
        }
    }
}
