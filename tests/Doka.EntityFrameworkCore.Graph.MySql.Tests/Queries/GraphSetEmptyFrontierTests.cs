namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies how a native reachability set ends after its last expansion.</summary>
public sealed class GraphSetEmptyFrontierTests
{
    private static readonly (long Source, long Destination)[] s_chain = [(1, 2), (2, 3)];
    private static readonly (long Source, long Destination)[] s_cycle = [(1, 2), (2, 3), (3, 1)];

    // WHY: Seed and the first expansion with its direct merge are the same for the chain and the cycle of three
    // nodes; the second expansion appends node 3.
    private static readonly string[] s_firstRounds =
    [
        "INSERT next",
        "INSERT current",
        "DELETE next",
        "INSERT visited",
        "INSERT next",
        "UPDATE visited",
        "DELETE current",
        "INSERT current",
        "DELETE next",
        "INSERT visited",
        "INSERT next",
        "DELETE current",
        "INSERT current",
        "DELETE next",
        "INSERT visited",
    ];

    private static readonly string[] s_installedCleanup =
        ["DELETE next", "DELETE current", "DELETE visited", "DELETE owner"];

    private readonly GraphDatabaseFixture _fixture;

    public GraphSetEmptyFrontierTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets native targets with both temporary and installed workset storage.</summary>
    public static TheoryData<string, bool> Targets => GraphSetQueryIntegrationTests.CacheTargets;

    /// <summary>
    /// Releases the frontier of an expansion without candidates and runs no compaction, clear or copy of the empty
    /// candidate role, each of which would also need its own warning check.
    /// </summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether the query uses explicitly installed result roles.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_EmptyFinalExpansion_ReleasesTheFrontierWithoutEmptyTransfers(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, installed, s_chain, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var reached = await Scope(context)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        // Assert
        var commands = database.Probe.Commands;
        string[] production = [.. s_firstRounds, "DELETE current"];

        Assert.Equal(
            new long[] { 2, 3 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Equal(Expected(installed, production), Transitions(commands));
        Assert.Equal(
            production.Length
            + (installed
                ? 1
                : 0),
            WarningChecks(commands));

        AssertReleased(
            transaction,
            context.Database.CurrentTransaction,
            database.Probe.OpenReaders,
            installed,
            commands);
    }

    /// <summary>
    /// Keeps compaction, clear and copy for an expansion whose candidates exist but were all visited before.
    /// </summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether the query uses explicitly installed result roles.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_FinalCandidatesAllVisited_KeepTheTransfersOfThatExpansion(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, installed, s_cycle, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var reached = await Scope(context)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        // Assert
        var commands = database.Probe.Commands;
        string[] production =
        [
            .. s_firstRounds,
            "INSERT next",
            "DELETE current",
            "INSERT current",
            "DELETE next",
            "INSERT visited",
        ];

        Assert.Equal(
            new long[] { 2, 3 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Equal(Expected(installed, production), Transitions(commands));
        Assert.Equal(
            production.Length
            + (installed
                ? 1
                : 0),
            WarningChecks(commands));

        AssertReleased(
            transaction,
            context.Database.CurrentTransaction,
            database.Probe.OpenReaders,
            installed,
            commands);
    }

    /// <summary>Surfaces a cancellation requested while the empty final expansion releases its frontier.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether the query uses explicitly installed result roles.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_CancellationAtTheFinalFrontierRelease_ThrowsAndReleasesEveryRole(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // WHY: The chain releases its frontier once per expansion; the third release belongs to the expansion that
        // found no candidate, which is where the read now ends.
        var interceptor = new CancelAtFrontierRelease(3, cancellation);
        await using var database = await CreateAsync(target, installed, s_chain, cancellationToken);
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(context)
            .ReachableFrom(1)
            .ToListAsync(cancellation.Token));

        var commands = database.Probe.Commands;
        var openReadersAfterFailure = database.Probe.OpenReaders;
        var transactionAfterFailure = context.Database.CurrentTransaction;
        var recovered = await Scope(context)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        // Assert
        string[] production = [.. s_firstRounds, "DELETE current"];

        Assert.True(interceptor.Canceled);
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.Equal(Expected(installed, production), Transitions(commands));
        AssertReleased(transaction, transactionAfterFailure, openReadersAfterFailure, installed, commands);
        Assert.Equal(
            new long[] { 2, 3 },
            recovered
                .Select(node => node.Key)
                .Order());
    }

    /// <summary>
    /// Completes with a transition budget that the non-empty expansions use up, because the final expansion finds no
    /// edge to examine.
    /// </summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether the query uses explicitly installed result roles.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_TransitionBudgetUsedUpBeforeAnEmptyFinalExpansion_Completes(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, installed, s_chain, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var reached = await Scope(context)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 2 })
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new long[] { 2, 3 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Equal(Expected(installed, [.. s_firstRounds, "DELETE current"]), Transitions(database.Probe.Commands));
    }

    /// <summary>
    /// Rejects a final expansion whose candidate edge exceeds a used-up transition budget and releases every role.
    /// </summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether the query uses explicitly installed result roles.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_TransitionBudgetUsedUpBeforeAVisitedCandidate_ThrowsAndReleasesEveryRole(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, installed, s_cycle, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(context)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 2 })
            .ReachableFrom(1)
            .ToListAsync(cancellationToken));

        // Assert
        var commands = database.Probe.Commands;

        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(Expected(installed, s_firstRounds), Transitions(commands));
        AssertReleased(
            transaction,
            context.Database.CurrentTransaction,
            database.Probe.OpenReaders,
            installed,
            commands);
    }

    private static GraphScope<long, long, SimpleEdgeKey<long>> Scope(
        NativeContext context
    ) => context
        .Graph<NativeDirectedGraph>()
        .InGraph(7)
        .Structural();

    private static string[] Expected(
        bool installed,
        string[] production
    ) => installed
        ?
        [
            "INSERT owner",
            .. production,
            .. s_installedCleanup,
        ]
        : production;

    private static string[] Transitions(
        IReadOnlyList<NativeCommandObservation> commands
    ) => commands
        .Select(command => Transition(command.Sql))
        .OfType<string>()
        .ToArray();

    private static int WarningChecks(
        IReadOnlyList<NativeCommandObservation> commands
    ) => commands.Count(command => command.Sql.StartsWith("SHOW COUNT(*) WARNINGS", StringComparison.Ordinal));

    /// <summary>Names a write to a work role by its verb and role, or returns null for every other command.</summary>
    private static string? Transition(
        string sql
    )
    {
        var verb = true switch
        {
            _ when sql.StartsWith("INSERT INTO `", StringComparison.Ordinal) => "INSERT",
            _ when sql.StartsWith("DELETE FROM `", StringComparison.Ordinal) => "DELETE",
            _ when sql.StartsWith("UPDATE `", StringComparison.Ordinal) => "UPDATE",
            _ => null,
        };

        if (verb is null)
        {
            return null;
        }

        var start = sql.IndexOf('`', StringComparison.Ordinal) + 1;
        var table = sql[start..sql.IndexOf('`', start)];

        return Role(table) is { } role
            ? verb + " " + role
            : null;
    }

    // WHY: Temporary roles are numbered in creation order (visited, current, next) after the producer slot; the
    // installed roles carry their names after the workset prefix.
    private static string? Role(
        string table
    ) => table switch
    {
        "EmptyFrontierOwner" => "owner",
        "EmptyFrontierResultVisited" => "visited",
        "EmptyFrontierResultCurrent" => "current",
        "EmptyFrontierResultNext" => "next",
        _ when !table.StartsWith("doka_g_", StringComparison.Ordinal) => null,
        _ when table.EndsWith("_0", StringComparison.Ordinal) => "visited",
        _ when table.EndsWith("_1", StringComparison.Ordinal) => "current",
        _ when table.EndsWith("_2", StringComparison.Ordinal) => "next",
        _ => null,
    };

    private static void AssertReleased(
        IDbContextTransaction transaction,
        IDbContextTransaction? currentTransaction,
        int openReaders,
        bool installed,
        IReadOnlyList<NativeCommandObservation> commands
    )
    {
        if (!installed)
        {
            Assert.Equal(
                3,
                commands.Count(command => command.Sql.StartsWith(
                    "DROP TEMPORARY TABLE `doka_g_",
                    StringComparison.Ordinal)));
        }

        Assert.Equal(0, openReaders);
        Assert.Same(transaction, currentTransaction);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        bool installed,
        IReadOnlyList<(long Source, long Destination)> edges,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);

                if (installed)
                {
                    model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("EmptyFrontier"));
                }
            },
            false,
            false,
            cancellationToken);

        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = 7 });

        for (long key = 1; key <= 3; key++)
        {
            seed.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = key,
                    Enabled = true,
                });
        }

        foreach (var (source, destination) in edges)
        {
            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = source,
                    ToId = destination,
                    Enabled = true,
                });
        }

        await seed.SaveChangesAsync(cancellationToken);

        return database;
    }

    /// <summary>Requests cancellation after the native release of a frontier with the given ordinal.</summary>
    private sealed class CancelAtFrontierRelease : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _cancellation;
        private readonly int _ordinal;
        private int _releases;

        internal CancelAtFrontierRelease(
            int ordinal,
            CancellationTokenSource cancellation
        )
        {
            _ordinal = ordinal;
            _cancellation = cancellation;
        }

        internal bool Canceled { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Canceled
                && Transition(GraphStatementText.WithoutSortSetting(command.CommandText)) == "DELETE current"
                && ++_releases == _ordinal)
            {
                Canceled = true;
                _cancellation.Cancel();
            }

            return ValueTask.FromResult(result);
        }
    }
}
