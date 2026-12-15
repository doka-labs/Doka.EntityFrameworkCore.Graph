namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVolatileProjectedInputTests
{
    /// <summary>Gets SQLite targets with a native scalar callback for cancellation during source dispatch.</summary>
    public static TheoryData<string> SqliteCancellationTargets
    {
        get
        {
            var data = new TheoryData<string>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                if (target.IsSqlite)
                {
                    data.Add(target.Alias);
                }
            }

            return data;
        }
    }

    /// <summary>Cancels before native projection capture without dropping an unowned table.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_CancellationBeforeNativeProjectionDispatch_CleansOnlyOwnedInputTables(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var tag = "cancel-before-native-capture-" + target;
        var interceptor = new CancelCompilation(tag, canceled);
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);

        // WHY: EF keys its shared provider cache by singleton interceptor identity. This interceptor
        // holds a per-case cancellation source that must not be retained after the test.
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(
            new DbContextOptionsBuilder<VolatileContext>(options)
                .AddInterceptors(interceptor)
                .EnableServiceProviderCaching(false)
                .Options));

        await PrepareAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var inputs = VolatileInputs(host)
            .TagWith(tag);

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs);

        interceptor.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(canceled.Token));
        var edges = await host.Edges.LongCountAsync(cancellationToken);
        var privateTables = await CountInputTablesAsync(host, database.Target, cancellationToken);
        _output.WriteLine("Captured cancellation-path failure:\n{0}", failure?.ToString() ?? "No exception.");
        var info = failure is null
            ? null
            : GraphFailures.Inspect(failure);

        // Assert
        Assert.True(interceptor.Triggered);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                .CancellationToken);

        Assert.Equal(0L, edges);
        Assert.Equal(0L, privateTables);
        Assert.NotNull(info);
        Assert.Empty(info.CleanupFailures);
        Assert.Equal(GraphRollbackDisposition.NoRollbackNeededHostUsable, info.Disposition);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Rolls back an earlier child after cancellation inside an acknowledged native capture table.</summary>

    // WHY: Native scalar callbacks are SQLite-specific. A provider-only run without SQLite has
    // no applicable row; selected SQLite cases still execute every cancellation assertion below.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqliteCancellationTargets))]
    public async Task ExecuteAsync_CancellationDuringNativeProjectionCopy_ReconcilesGroupAndTransactionalTempCleanup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var native = Assert.IsType<SqliteConnection>(host.Database.GetDbConnection());
        var calls = 0;
        native.CreateFunction(
            "graph_input_cancel_sample",
            () =>
            {
                calls++;

                // WHY: The SQLite connection owning this callback is disposed before the captured cancellation source.
                // ReSharper disable once AccessToDisposedClosure
                canceled.Cancel();

                return 0.5d;
            },
            isDeterministic: false);

        var inputs = CancellationSampleInputs(host);
        var writer = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var completedChildren = 0;
        var effectiveCancellationToken = CancellationToken.None;
        Exception? childFailure = null;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (group, callbackCancellationToken) =>
            {
                effectiveCancellationToken = callbackCancellationToken;
                _ = await group
                    .WithData(VolatileGraph.Payload)
                    .AddNamedEdgeAsync(
                        99L,
                        new EdgeInput<long>(1, 2),
                        new VolatilePayload(0.125d, 0.125d),
                        callbackCancellationToken);

                completedChildren++;

                try
                {
                    _ = await group
                        .WithData(VolatileGraph.Payload)
                        .AddNamedEdgesFrom(inputs)
                        .ExecuteAsync(callbackCancellationToken);
                }
                catch (Exception original)
                {
                    childFailure = original;

                    throw;
                }
            },
            canceled.Token));

        var nativeCancellation =
            await ObserveNativeCancellationAsync(host, effectiveCancellationToken, cancellationToken);

        var edges = await host.Edges.LongCountAsync(cancellationToken);
        var privateTables = await CountInputTablesAsync(host, database.Target, cancellationToken);
        _output.WriteLine("Captured cancellation-path failure:\n{0}", failure?.ToString() ?? "No exception.");
        var info = failure is null
            ? null
            : GraphFailures.Inspect(failure);

        // Assert
        Assert.Equal(1, completedChildren);
        Assert.True(calls > 0);
        Assert.Equal(canceled.Token, effectiveCancellationToken);
        Assert.Same(childFailure, failure);
        AssertSameCancellationAsDriver(failure, nativeCancellation);
        Assert.Equal(0L, edges);
        Assert.Equal(0L, privateTables);
        Assert.NotNull(info);
        Assert.Empty(info.CleanupFailures);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info.Disposition);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Projects every input through the native scalar that requests cancellation while it is copied.</summary>
    private static IQueryable<GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>> CancellationSampleInputs(
        VolatileContext host
    )
    {
        var sampled = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                Sample = CancellationSample(),
            });

        return sampled.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(
            new NamedEdgeInput<long, long>(row.Id, new EdgeInput<long>(1, 2)),
            GraphValue.Specified(new VolatilePayload(row.Sample, row.Sample))));
    }

    private static void AssertSameCancellationAsDriver(
        Exception? failure,
        Exception? nativeCancellation
    )
    {
        var originalCancellation = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        var driverCancellation = Assert.IsType<OperationCanceledException>(nativeCancellation, exactMatch: false);
        Assert.Equal(driverCancellation.GetType(), originalCancellation.GetType());
        Assert.Equal(driverCancellation.CancellationToken, originalCancellation.CancellationToken);
    }

    private static IQueryable<GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>> VolatileInputs(
        VolatileContext host
    )
    {
        var sampled = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                Sample = EF.Functions.Random(),
            });

        return sampled.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(
            new NamedEdgeInput<long, long>(row.Id, new EdgeInput<long>(1, 2)),
            GraphValue.Specified(new VolatilePayload(row.Sample, row.Sample))));
    }

    private static double CancellationSample() => throw new InvalidOperationException("Native SQL function only.");

    private static async Task<long> CountInputTablesAsync(
        DbContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = (host.Database.CurrentTransaction
                ?? throw new InvalidOperationException(
                    "The input cleanup oracle requires its actual Host transaction."))
            .GetDbTransaction();

        // WHY: Every test session holds exclusive catalog locks on its own temporary tables until its transaction ends;
        // a locking scan of tempdb.sys.tables then waits on parallel sessions doing the same and deadlocks (captured on
        // SQL Server 2025). NOLOCK reads the catalog without those waits; the session filter keeps the count exact.
        command.CommandText = true switch
        {
            _ when target.IsSqlite =>
                "SELECT COUNT(*) FROM sqlite_temp_master WHERE type = 'table' AND name GLOB 'dg_input_*'",
            _ when target.IsPostgres => """
            SELECT COUNT(*)
            FROM pg_catalog.pg_class
            WHERE relnamespace = pg_my_temp_schema() AND relname LIKE 'dg_input_%'
            """,
            _ => """
                SELECT COUNT_BIG(*)
                FROM tempdb.sys.tables WITH (NOLOCK)
                WHERE name LIKE '#dg[_]input[_]%' AND CHARINDEX('___', name) > 0 AND object_id =
                OBJECT_ID(N'tempdb..' + LEFT(name, CHARINDEX('___', name) - 1))
                """,
        };

        var count = await command.ExecuteScalarAsync(cancellationToken);

        return Convert.ToInt64(count, CultureInfo.InvariantCulture);
    }

    private static async Task<Exception?> ObserveNativeCancellationAsync(
        DbContext host,
        CancellationToken effectiveCancellationToken,
        CancellationToken controlCancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = (host.Database.CurrentTransaction
                ?? throw new InvalidOperationException("The native cancellation oracle requires its Host transaction."))
            .GetDbTransaction();

        command.CommandText = "SELECT 1 WHERE 0";
        await using var reader = await command.ExecuteReaderAsync(controlCancellationToken);

        // WHY: The runtime's inherited DbDataReader cancellation task may retain a different
        // token than the caller supplied. Compare the actual native contract and exception identity;
        // changing the Graph exception to manufacture the caller token would hide its origin.

        return await Record.ExceptionAsync(async () => { _ = await reader.ReadAsync(effectiveCancellationToken); });
    }

    private sealed class CancelCompilation : IQueryExpressionInterceptor
    {
        private readonly CancellationTokenSource _cancellation;
        private readonly string _tag;

        public CancelCompilation(
            string tag,
            CancellationTokenSource cancellation
        )
        {
            _tag = tag;
            _cancellation = cancellation;
        }

        internal bool Armed { get; set; }
        internal bool Triggered { get; private set; }

        /// <inheritdoc />
        public Expression QueryCompilationStarting(
            Expression queryExpression,
            QueryExpressionEventData eventData
        )
        {
            if (Armed && !Triggered)
            {
                var marker = new TagFinder(_tag);
                marker.Visit(queryExpression);

                if (marker.Found)
                {
                    // WHY: CreateDbCommand prepares the genuine source command without an EF
                    // execution logger. Compilation is the public callback before raw capture dispatch.
                    Triggered = true;
                    _cancellation.Cancel();
                }
            }

            return queryExpression;
        }
    }

    private sealed class TagFinder : ExpressionVisitor
    {
        private readonly string _tag;

        public TagFinder(
            string tag
        )
        {
            _tag = tag;
        }

        internal bool Found { get; private set; }

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            if (node.Method.DeclaringType == typeof(EntityFrameworkQueryableExtensions)
                && node.Method.Name == nameof(EntityFrameworkQueryableExtensions.TagWith)
                && node.Arguments[1] is ConstantExpression { Value: string value }
                && value == _tag)
            {
                Found = true;
            }

            return base.VisitMethodCall(node);
        }
    }
}
