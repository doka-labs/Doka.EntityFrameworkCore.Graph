namespace Doka.Graph.Providers.Tests;

/// <summary>Checks genuine EF Host-save receipts across the complete original interceptor aggregate.</summary>
public sealed class ProviderHostReceiptTests
{
    private const string AttemptedLabel = "attempted-through-real-host-save";
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostReceiptTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets five distinct receipt faults for each expressly selected native provider target.</summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var result = new TheoryData<string, string>();
            string[] faults = ["suppressed", "parameter", "command-text", "replaced-reader", "missing-reader"];

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                foreach (var fault in faults)
                {
                    result.Add(target.Alias, fault);
                }
            }

            return result;
        }
    }

    /// <summary>
    /// Rejects forged receipts while retaining the actual Host callback and its outer rollback boundary.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task SaveGraphHostChangesAsync_ForgedEfReceipt_CannotPublishHostSuccessOrDiscardOuterWork(
        string target,
        string fault
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await ProviderSeed.InitializeAsync(seed, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        }

        using var interceptor = new ReceiptInterceptor(fault);
        await using var host = CreateInterceptedHost(database, interceptor);

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await host
            .Inputs
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update.SetProperty(row => row.Correlation, "outer-prefix"),
                cancellationToken);

        var tracked = await host.Edges.SingleAsync(cancellationToken);
        tracked.Label = AttemptedLabel;
        var callbacks = 0;
        interceptor.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(() => host.SaveGraphHostChangesAsync(
            async callbackCancellationToken =>
            {
                callbacks++;

                // WHY: The actual EF save is the behavior under test; a Graph writer would bypass
                // the native command/parameter/reader receipt boundary these faults attempt to forge.
                return await host.SaveChangesAsync(callbackCancellationToken);
            },
            cancellationToken));

        interceptor.Armed = false;
        var suppliedReaderClosed = interceptor.SuppliedReader?.IsClosed;
        var originalReaderClosed = interceptor.OriginalReader?.IsClosed;
        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var prefix = await host
            .Inputs
            .Where(row => row.Id == 1)
            .Select(row => row.Correlation)
            .SingleAsync(cancellationToken);

        var recovered = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var retainedTransaction = host.Database.CurrentTransaction;
        var retainedTrackedLabel = tracked.Label;
        var retainedState = host.Entry(tracked)
            .State;

        await transaction.CommitAsync(cancellationToken);
        await using var observer = database.CreateContext();
        var committedLabel = await observer
            .Edges
            .AsNoTracking()
            .Select(row => row.Label)
            .SingleAsync(cancellationToken);

        var committedPrefix = await observer
            .Inputs
            .Where(row => row.Id == 1)
            .Select(row => row.Correlation)
            .SingleAsync(cancellationToken);

        // Assert
        AssertRejectedAsInvalidRequest(failure);
        Assert.Equal(1, callbacks);
        AssertFaultReceipts(fault, interceptor, suppliedReaderClosed, originalReaderClosed);
        AssertSavedStateRestored(stored, prefix, recovered);
        Assert.Same(transaction, retainedTransaction);
        Assert.Equal(AttemptedLabel, retainedTrackedLabel);
        Assert.Equal(EntityState.Modified, retainedState);
        Assert.Equal("edge-11", committedLabel);
        Assert.Equal("outer-prefix", committedPrefix);
    }

    private static ProviderContext CreateInterceptedHost(
        ProviderDatabase database,
        ReceiptInterceptor interceptor
    ) => database.CreateContext<ProviderContext>(options => new ProviderContext(
        new DbContextOptionsBuilder<ProviderContext>(options).AddInterceptors(interceptor)
            .Options));

    private static void AssertRejectedAsInvalidRequest(
        Exception? failure
    )
    {
        var rejected = failure is DbUpdateException { InnerException: GraphQueryException nested }
            ? nested
            : Assert.IsType<GraphQueryException>(failure);

        Assert.Equal(GraphQueryFailureReason.InvalidRequest, rejected.Reason);
    }

    private static void AssertSavedStateRestored(
        ProviderEdge stored,
        string prefix,
        List<NodeReference<long, long>> recovered
    )
    {
        Assert.Equal("edge-11", stored.Label);
        Assert.Equal("outer-prefix", prefix);
        Assert.Equal(
            4L,
            Assert.Single(recovered)
                .Key);
    }

    private static void AssertFaultReceipts(
        string fault,
        ReceiptInterceptor interceptor,
        bool? suppliedReaderClosed,
        bool? originalReaderClosed
    )
    {
        Assert.Equal(1, interceptor.ExecutingCount);
        Assert.Equal(
            fault is "replaced-reader" or "missing-reader"
                ? 1
                : 0,
            interceptor.ExecutedCount);

        Assert.Equal(
            fault is "suppressed" or "replaced-reader"
                ? true
                : null,
            suppliedReaderClosed);

        Assert.Equal(
            fault is "replaced-reader" or "missing-reader"
                ? true
                : null,
            originalReaderClosed);
    }

    /// <summary>
    /// Changes only one real EF save command; fixture preparation and Graph native reads are untouched.
    /// </summary>
    private sealed class ReceiptInterceptor : DbCommandInterceptor, IDisposable
    {
        private readonly string _fault;

        private DbCommand? _selected;
        private DataTable? _syntheticTable;

        public ReceiptInterceptor(
            string fault
        )
        {
            _fault = fault;
        }

        internal bool Armed { get; set; }
        internal int ExecutingCount { get; private set; }
        internal int ExecutedCount { get; private set; }
        internal DbDataReader? SuppliedReader { get; private set; }
        internal DbDataReader? OriginalReader { get; private set; }

        public void Dispose()
        {
            // WHY: Tests snapshot production cleanup before this fallback, so an assertion failure
            // reports leaked ownership without leaving the test's synthetic/native reader behind.
            SuppliedReader?.Dispose();
            OriginalReader?.Dispose();
            _syntheticTable?.Dispose();
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result
        ) => Executing(command, eventData, result);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        ) => new(Executing(command, eventData, result));

        public override DbDataReader ReaderExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result
        ) => Executed(command, result);

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        ) => new(Executed(command, result));

        private InterceptionResult<DbDataReader> Executing(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result
        )
        {
            if (!Armed
                || _selected is not null
                || eventData.CommandSource is not CommandSource.SaveChanges
                || !command.CommandText.Contains("ProviderEdges", StringComparison.Ordinal))
            {
                return result;
            }

            _selected = command;
            ExecutingCount++;

            switch (_fault)
            {
                case "suppressed":
                    return InterceptionResult<DbDataReader>.SuppressWithResult(CreateSynthetic());
                case "parameter":
                    for (var index = 0; index < command.Parameters.Count; index++)
                    {
                        var parameter = command.Parameters[index];

                        if (parameter.Value is not AttemptedLabel)
                        {
                            continue;
                        }

                        parameter.Value = "forged-native-value";

                        return result;
                    }

                    throw new InvalidOperationException("The fixture did not find the real Host label parameter.");
                case "command-text":
                    command.CommandText += " /* Host receipt fault */";
                    break;
            }

            return result;
        }

        private DbDataReader Executed(
            DbCommand command,
            DbDataReader result
        )
        {
            if (!Armed
                || !ReferenceEquals(command, _selected))
            {
                return result;
            }

            ExecutedCount++;

            if (_fault is "replaced-reader" or "missing-reader")
            {
                // WHY: The interceptor does not close the genuine reader; rejecting a transferred
                // result must leave cleanup with the actual observer that witnessed its native birth.
                OriginalReader = result;

                return _fault is "missing-reader"
                    ? null!
                    : CreateSynthetic();
            }

            return result;
        }

        private DbDataReader CreateSynthetic()
        {
            _syntheticTable = new DataTable("ForgedHostReceipt");
            _syntheticTable.Columns.Add("Affected", typeof(int));
            _syntheticTable.Rows.Add(1);
            SuppliedReader = _syntheticTable.CreateDataReader();

            return SuppliedReader;
        }
    }
}
