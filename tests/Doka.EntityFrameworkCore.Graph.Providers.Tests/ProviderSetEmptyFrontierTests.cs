namespace Doka.Graph.Providers.Tests;

/// <summary>Verifies how a native reachability set ends after its last expansion on the portable providers.</summary>
public sealed class ProviderSetEmptyFrontierTests
{
    private const long Chain = 1;
    private const long Cycle = 2;

    private static readonly string[] s_installedRoles =
    [
        "PairWorkOwner",
        "PairWorkResultVisited",
        "PairWorkResultCurrent",
        "PairWorkResultNext",
    ];

    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSetEmptyFrontierTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Combines every selected native target with each explicit workspace storage mode.</summary>
    public static TheoryData<string, bool> Cases => ProviderPairWorksetTests.Cases;

    /// <summary>
    /// Runs the compaction, clear and copy of the candidate role only in a final expansion whose candidates were all
    /// visited; a final expansion without candidates only releases its frontier.
    /// </summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether the query uses explicitly installed result roles.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_EmptyFinalExpansion_SkipsTheTransfersAVisitedFinalCandidateKeeps(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var database = resources.Own(await _fixture.CreateAsync(target, cancellationToken, false));

        var probe = resources.Own(await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken));
        var host = resources.Own(await CreateHostAsync(database, installed, null, probe.Connection, cancellationToken));
        resources.Own(await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken));

        // WHY: The first read of a context qualifies the workspace once; the measured reads repeat only per-read work.
        await ReachedAsync(host, Cycle, null, cancellationToken);
        var start = probe.Capture();

        // Act
        var chain = await ReachedAsync(host, Chain, null, cancellationToken);
        var middle = probe.Capture();
        var cycle = await ReachedAsync(host, Cycle, null, cancellationToken);
        var end = probe.Capture();

        // Assert
        Assert.Equal(["beta", "gamma"], chain);
        Assert.Equal(["beta", "gamma"], cycle);

        // WHY: Both reads run the same seed and the same two non-empty expansions, and both release the frontier of
        // the final expansion. Only in the cycle does that expansion find an edge: its scan takes two more native
        // reads than the empty scan of the chain, and it appends the edge and compacts, clears and copies the
        // candidate role. Without the early end, the chain would also compact, clear and copy and differ by 3.
        Assert.Equal(
            6,
            end.Since(middle)
                .Starts
            - middle.Since(start)
                .Starts);
    }

    /// <summary>Surfaces a cancellation requested during the final expansion that finds no candidate.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether the query uses explicitly installed result roles.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_CancellationInTheEmptyFinalExpansion_ThrowsAndReleasesEveryRole(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var database = resources.Own(await _fixture.CreateAsync(target, cancellationToken, false));

        var cancellation = resources.OwnSynchronous(CancellationTokenSource.CreateLinkedTokenSource(cancellationToken));

        // WHY: Each expansion reads the edges of its frontier once; the third read belongs to the final expansion,
        // which finds no edge.
        var interceptor = new CancelAtEdgeRead(3, cancellation);
        var host = resources.Own(await CreateHostAsync(database, installed, interceptor, null, cancellationToken));
        var transaction = resources.Own(
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken));

        // Act
        var failure = await Record.ExceptionAsync(() => ReachedAsync(host, Chain, null, cancellation.Token));
        var remainingRoles = await CountRemainingRolesAsync(
            database.Target,
            host,
            transaction,
            installed,
            cancellationToken);

        var transactionAfterRelease = host.Database.CurrentTransaction;
        var reachedAfterCancellation = await ReachedAsync(host, Chain, null, cancellationToken);

        // Assert
        Assert.True(interceptor.Canceled);
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.Equal(0L, remainingRoles);
        Assert.Same(transaction, transactionAfterRelease);
        Assert.Equal(["beta", "gamma"], reachedAfterCancellation);
    }

    /// <summary>
    /// Completes with a transition budget that the non-empty expansions use up, because the final expansion finds no
    /// edge to examine.
    /// </summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether the query uses explicitly installed result roles.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_TransitionBudgetUsedUpBeforeAnEmptyFinalExpansion_CompletesAndReleasesEveryRole(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var database = resources.Own(await _fixture.CreateAsync(target, cancellationToken, false));

        var host = resources.Own(await CreateHostAsync(database, installed, null, null, cancellationToken));
        var transaction = resources.Own(
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken));

        // Act
        var reached = await ReachedAsync(host, Chain, 2, cancellationToken);
        var remainingRoles = await CountRemainingRolesAsync(
            database.Target,
            host,
            transaction,
            installed,
            cancellationToken);

        // Assert
        Assert.Equal(["beta", "gamma"], reached);
        Assert.Equal(0L, remainingRoles);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Rejects a final expansion whose candidate edge exceeds a used-up transition budget and releases every role.
    /// </summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether the query uses explicitly installed result roles.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_TransitionBudgetUsedUpBeforeAVisitedCandidate_ThrowsAndReleasesEveryRole(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var database = resources.Own(await _fixture.CreateAsync(target, cancellationToken, false));

        var host = resources.Own(await CreateHostAsync(database, installed, null, null, cancellationToken));
        var transaction = resources.Own(
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken));

        // Act
        var failure = await Record.ExceptionAsync(() => ReachedAsync(host, Cycle, 2, cancellationToken));
        var remainingRoles = await CountRemainingRolesAsync(
            database.Target,
            host,
            transaction,
            installed,
            cancellationToken);

        var transactionAfterRelease = host.Database.CurrentTransaction;
        var reachedAfterBudgetFailure = await ReachedAsync(host, Cycle, null, cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0L, remainingRoles);
        Assert.Same(transaction, transactionAfterRelease);
        Assert.Equal(["beta", "gamma"], reachedAfterBudgetFailure);
    }

    private static async Task<PairContext> CreateHostAsync(
        ProviderDatabase database,
        bool installed,
        IInterceptor? interceptor,
        DbConnection? sharedConnection,
        CancellationToken cancellationToken
    )
    {
        var probe = new PairProbe(database.Target, installed);
        var host = database.CreateContext<PairContext>(
            options =>
            {
                var configured = interceptor is null
                    ? options
                    : new DbContextOptionsBuilder<PairContext>(options).AddInterceptors(interceptor)
                        .Options;

                return installed
                    ? new PairInstalledContext(configured, probe)
                    : new PairTemporaryContext(configured, probe);
            },
            sharedConnection: sharedConnection);

        try
        {
            await host.Database.EnsureCreatedAsync(cancellationToken);
            host.AddRange(new PairInstance { Id = Chain }, new PairInstance { Id = Cycle });

            foreach (var graph in new[] { Chain, Cycle })
            {
                for (var index = 0; index < 3; index++)
                {
                    host.Add(
                        new PairNode
                        {
                            Graph = graph,
                            StorageId = index + 1,
                            Key = PairContext.Keys[index],
                        });
                }

                host.AddRange(Edge(graph, 11, "alpha", "beta"), Edge(graph, 12, "beta", "gamma"));
            }

            host.Add(Edge(Cycle, 13, "gamma", "alpha"));
            await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
            host.ChangeTracker.Clear();

            return host;
        }
        catch
        {
            await host.DisposeAsync();

            throw;
        }
    }

    private static async Task<string[]> ReachedAsync(
        PairContext host,
        long graph,
        long? maximumTransitions,
        CancellationToken cancellationToken
    )
    {
        var scope = host
            .Graph<PairGraph>()
            .InGraph(graph);

        if (maximumTransitions is { } maximum)
        {
            scope = scope.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = maximum });
        }

        var reached = await scope
            .ReachableFrom("alpha")
            .ToListAsync(cancellationToken);

        return reached
            .Select(node => node.Key)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static PairEdge Edge(
        long graph,
        long id,
        string from,
        string to
    ) => new()
    {
        Graph = graph,
        Id = id,
        From = from,
        To = to,
    };

    private static async Task<long> CountRemainingRolesAsync(
        ProviderTarget target,
        PairContext host,
        IDbContextTransaction transaction,
        bool installed,
        CancellationToken cancellationToken
    )
    {
        var connection = host.Database.GetDbConnection();
        var native = transaction.GetDbTransaction();
        return installed
            ? await CountAsync(
                connection,
                native,
                string.Join(
                    " + ",
                    s_installedRoles.Select(table => $$"""(SELECT COUNT(*) FROM {{Quote(target, table)}})""")),
                cancellationToken)
            : await CountAsync(connection, native, TemporaryRolesSql(target), cancellationToken);
    }

    private static async Task<long> CountAsync(
        DbConnection connection,
        DbTransaction transaction,
        string count,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT " + count;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    // WHY: Every temporary result role is named dg_ plus a GUID; the catalog filters keep the count to this session.
    // SQL Server reads tempdb.sys.tables without locks for the reason PairProbe names.
    private static string TemporaryRolesSql(
        ProviderTarget target
    ) => true switch
    {
        _ when target.IsSqlite =>
            "(SELECT COUNT(*) FROM sqlite_temp_master WHERE type = 'table' AND name LIKE 'dg\\_%' ESCAPE '\\')",
        _ when target.IsPostgres => """
        (SELECT COUNT(*) FROM pg_class
        WHERE relnamespace = pg_my_temp_schema() AND relkind = 'r' AND relname LIKE 'dg\_%')
        """,
        _ => """
            (SELECT COUNT(*) FROM tempdb.sys.tables WITH (NOLOCK)
            WHERE name LIKE '#dg[_]%' AND CHARINDEX('___', name) > 0
            AND object_id = OBJECT_ID(N'tempdb..' + LEFT(name, CHARINDEX('___', name) - 1)))
            """,
    };

    private static string Quote(
        ProviderTarget target,
        string table
    ) => target.IsSqlServer
        ? $$"""[{{table}}]"""
        : $$"""
        "{{table}}"
        """;

    /// <summary>Requests cancellation after the native execution of the edge read with the given ordinal.</summary>
    private sealed class CancelAtEdgeRead : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _cancellation;
        private readonly int _ordinal;
        private int _reads;

        internal CancelAtEdgeRead(
            int ordinal,
            CancellationTokenSource cancellation
        )
        {
            _ordinal = ordinal;
            _cancellation = cancellation;
        }

        internal bool Canceled { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Canceled
                && command.CommandText.Contains("PairEdges", StringComparison.Ordinal)
                && ++_reads == _ordinal)
            {
                Canceled = true;
                _cancellation.Cancel();
            }

            return ValueTask.FromResult(result);
        }
    }
}
