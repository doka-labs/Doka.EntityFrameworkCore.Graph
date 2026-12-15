namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Runs reads and removals over Host tables with alternate physical primary key types.</summary>
public sealed class GraphLocatorTypeMatrixTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphLocatorTypeMatrixTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string> LocatorTypes()
    {
        var cases = new TheoryData<string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            foreach (var type in new[]
                {
                    "datetime",
                    "date",
                    "time",
                    "float",
                    "double",
                    "bit",
                    "year",
                    "enum",
                    "set",
                })
            {
                cases.Add(target, type);
            }
        }

        return cases;
    }

    /// <summary>Exercises physical locator order independently of the graph's logical long identities.</summary>
    [Theory]
    [MemberData(nameof(LocatorTypes))]
    public async Task RemoveAsync_NativeLocator_PreservesTheOtherRows(
        string target,
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await ArrangeAsync(target, type, cancellationToken);

        // Act
        var outcome = await scenario.RemoveForwardEdgeAsync(cancellationToken);

        // Assert
        Assert.True(outcome.ForwardBefore);
        Assert.True(outcome.BackwardBefore);
        Assert.False(outcome.ForwardAfter);
        Assert.True(outcome.BackwardAfter);
        Assert.Equal(102L, outcome.RemainingEdge);
        Assert.Equal(2, outcome.RemainingNodes);
    }

    private Task<ILocatorScenario> ArrangeAsync(
        string target,
        string type,
        CancellationToken cancellationToken
    ) => type switch
    {
        "datetime" => ArrangeAsync(
            target,
            new DateTime(
                2026,
                1,
                1,
                10,
                0,
                0,
                0,
                1,
                DateTimeKind.Unspecified),
            new DateTime(
                2026,
                1,
                1,
                10,
                0,
                0,
                0,
                2,
                DateTimeKind.Unspecified),
            new DateTime(
                2026,
                1,
                1,
                10,
                0,
                0,
                0,
                3,
                DateTimeKind.Unspecified),
            "datetime(6)",
            cancellationToken),
        "date" => ArrangeAsync(
            target,
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 1, 2),
            new DateOnly(2026, 1, 3),
            "date",
            cancellationToken),
        "time" => ArrangeAsync(
            target,
            new TimeOnly(10, 0, 0, 0, 1),
            new TimeOnly(10, 0, 0, 0, 2),
            new TimeOnly(10, 0, 0, 0, 3),
            "time(6)",
            cancellationToken),
        "float" => ArrangeAsync(target, 1.1f, 2.2f, 3.3f, "float", cancellationToken),
        "double" => ArrangeAsync(target, 1.1d, 2.2d, 3.3d, "double", cancellationToken),
        "bit" => ArrangeAsync(target, 1UL, 2UL, 3UL, "bit(8)", cancellationToken),
        "enum" => ArrangeAsync(target, "z", "a", "m", "enum('z','a','m')", cancellationToken),
        "set" => ArrangeAsync(target, "z", "a", "z,a", "set('z','a')", cancellationToken),
        _ => ArrangeAsync<short>(target, 2001, 2002, 2003, "year", cancellationToken),
    };

    /// <summary>Pairs each native target with out-of-order enumeration labels and set members.</summary>
    public static TheoryData<string, string> OrderedLabels()
    {
        var cases = new TheoryData<string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, "enum('z','a','m')");
            cases.Add(target, "set('z','a','m')");
        }

        return cases;
    }

    /// <summary>Forces one-row pages across a declaration order that differs from the text order.</summary>
    [Theory]
    [MemberData(nameof(OrderedLabels))]
    public async Task ReadAsync_LabelLocator_VisitsEveryRowExactlyOnce(
        string target,
        string columnType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure<string>(model, columnType),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `LocatorNodes` (`Locator`,`Code`) VALUES ('z',1),('a',2),('m',3)",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<LocatorGraph>()
                .InGraph(7L)
                .Binding,
            execution,
            new MySqlGraphMutationBoundary(),
            cancellationToken);

        var metadata = context.Model.FindEntityType(typeof(LocatorNode<string>))!;
        var code = metadata.FindProperty(nameof(LocatorNode<>.Code))!;
        List<long> actual = [];

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken))
        using (var cursor = range.OpenCursor([code]))
        {
            // WHY: Request one row beyond the fixture to expose a repeated position without an infinite test.
            while (actual.Count < 4
                && await cursor.ReadAsync(1, cancellationToken) is { } page)
            {
                using (page)
                {
                    actual.Add((long)page.Value(0, code)!);
                }
            }
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 2, 3, 1 }, actual);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    private async Task<ILocatorScenario> ArrangeAsync<TLocator>(
        string target,
        TLocator first,
        TLocator second,
        TLocator edge,
        string columnType,
        CancellationToken cancellationToken
    )
        where TLocator : notnull
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure<TLocator>(model, columnType),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var context = database.CreateContext();
        context.Add(
            new LocatorNode<TLocator>
            {
                Locator = first,
                Code = 1,
            });

        context.Add(
            new LocatorNode<TLocator>
            {
                Locator = second,
                Code = 2,
            });

        context.Add(
            new LocatorEdge<TLocator>
            {
                Locator = edge,
                Id = 101,
                From = 1,
                To = 2,
            });

        context.Add(
            new LocatorEdge<TLocator>
            {
                Locator = first,
                Id = 102,
                From = 2,
                To = 1,
            });

        await context.SaveChangesAsync(cancellationToken);
        var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LocatorGraph>()
            .InGraph(7L)
            .Structural();

        return new LocatorScenario<TLocator>(database, context, transaction, graph);
    }

    private static void Configure<TLocator>(
        ModelBuilder model,
        string columnType
    )
        where TLocator : notnull
    {
        var node = model
            .Entity<LocatorNode<TLocator>>()
            .ToTable("LocatorNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => row.Locator);
        node
            .Property(row => row.Locator)
            .HasColumnType(columnType)
            .ValueGeneratedNever();

        var edge = model
            .Entity<LocatorEdge<TLocator>>()
            .ToTable("LocatorEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => row.Locator);
        edge
            .Property(row => row.Locator)
            .HasColumnType(columnType)
            .ValueGeneratedNever();

        model.HasGraph<LocatorGraph>(graph =>
        {
            graph
                .HasIdentity("locator.type.matrix")
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(7L);

            graph.Nodes<LocatorNode<TLocator>>(source => source.HasNodeKey(row => row.Code));
            graph.Edges<LocatorEdge<TLocator>>(source => source
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }

    /// <summary>Removes the forward edge of one locator type and reads reachability and rows around it.</summary>
    private interface ILocatorScenario : IAsyncDisposable
    {
        Task<LocatorOutcome> RemoveForwardEdgeAsync(
            CancellationToken cancellationToken
        );
    }

    private sealed record LocatorOutcome(
        bool ForwardBefore,
        bool BackwardBefore,
        bool ForwardAfter,
        bool BackwardAfter,
        long RemainingEdge,
        int RemainingNodes
    );

    /// <summary>Owns the database, context and transaction of one locator case until the test ends.</summary>
    private sealed class LocatorScenario<TLocator> : ILocatorScenario
        where TLocator : notnull
    {
        private readonly NativeContext _context;
        private readonly NativeDatabase _database;
        private readonly GraphScope<long, long, long> _graph;
        private readonly IDbContextTransaction _transaction;

        internal LocatorScenario(
            NativeDatabase database,
            NativeContext context,
            IDbContextTransaction transaction,
            GraphScope<long, long, long> graph
        )
        {
            _database = database;
            _context = context;
            _transaction = transaction;
            _graph = graph;
        }

        public async Task<LocatorOutcome> RemoveForwardEdgeAsync(
            CancellationToken cancellationToken
        )
        {
            var forwardBefore = await _graph.CanReachAsync(1L, 2L, cancellationToken);
            var backwardBefore = await _graph.CanReachAsync(2L, 1L, cancellationToken);
            await _graph
                .Mutations()
                .Edge(101L)
                .RemoveAsync(cancellationToken);

            var forwardAfter = await _graph.CanReachAsync(1L, 2L, cancellationToken);
            var backwardAfter = await _graph.CanReachAsync(2L, 1L, cancellationToken);
            var remainingEdge = await _context
                .Set<LocatorEdge<TLocator>>()
                .Select(row => row.Id)
                .SingleAsync(cancellationToken);

            var remainingNodes = await _context
                .Set<LocatorNode<TLocator>>()
                .CountAsync(cancellationToken);

            return new LocatorOutcome(
                forwardBefore,
                backwardBefore,
                forwardAfter,
                backwardAfter,
                remainingEdge,
                remainingNodes);
        }

        public async ValueTask DisposeAsync()
        {
            await _transaction.DisposeAsync();
            await _context.DisposeAsync();
            await _database.DisposeAsync();
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocatorGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocatorNode<TLocator>
        where TLocator : notnull
    {
        public TLocator Locator { get; set; } = default!;
        public long Code { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocatorEdge<TLocator>
        where TLocator : notnull
    {
        public TLocator Locator { get; set; } = default!;
        public long Id { get; set; }
        public long From { get; set; }
        public long To { get; set; }
    }
}
