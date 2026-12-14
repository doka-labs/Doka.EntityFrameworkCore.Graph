namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Proves cyclic pair completeness on either side of the session recursion limit.</summary>
public sealed partial class GraphSelectedClosureTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphSelectedClosureTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets each configured native server with a sufficient and an insufficient recursion limit.</summary>
    public static TheoryData<string, bool> Targets => GraphSetQueryIntegrationTests.CacheTargets;

    /// <summary>Exercises the last complete preflight page and its overflow witness.</summary>
    public static TheoryData<string, int, bool> PopulationSizes
    {
        get
        {
            var sizes = new TheoryData<string, int, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                sizes.Add(target.Alias, 128, false);
                sizes.Add(target.Alias, 129, false);
                sizes.Add(target.Alias, 129, true);
            }

            return sizes;
        }
    }

    [Theory]
    [MemberData(nameof(PopulationSizes))]
    public async Task ToListAsync_IndependentStar_BoundsInspectionWithoutTruncatingTheWalk(
        string target,
        int size,
        bool extend
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await SeedStarAsync(context, size, extend, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var pairs = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ConnectionsFrom(node => node.Key == 1)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken);

        // Assert
        var expected = Enumerable
            .Range(
                2,
                extend
                    ? size + 1
                    : 2)
            .Select(key => ((long)key, key == 2));

        Assert.Equal(
            expected,
            pairs
                .Select(pair => (pair.Target.Key, pair.IsDirect))
                .Order());

        var proof = Assert.Single(
            database.Probe.Commands,
            command => command.Sql.Contains("LIMIT 129) AS dg_inspection", StringComparison.Ordinal));

        Assert.Contains("AS dg_short_walk", proof.Sql, StringComparison.Ordinal);
        Assert.Contains("FORCE INDEX (`PRIMARY`)", proof.Sql, StringComparison.Ordinal);
        Assert.Equal(
            !extend,
            database.Probe.Commands.Any(command => command.Sql.Contains("WITH RECURSIVE", StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_ReachableMissingDestination_RetainsOrderedDiagnostic(
        string target,
        bool firstHop
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await SeedStarAsync(context, 129, false, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: Isolate a corrupted stored edge without disabling any checks during the walk.
        var missing = firstHop
            ? 2L
            : 3L;

        await context.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 0", cancellationToken);
        await context
            .Set<NativeNode>()
            .Where(node => node.GraphId == 7 && node.Id == missing)
            .ExecuteDeleteAsync(cancellationToken);

        await context.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 1", cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ConnectionsFrom(node => node.Key == 1)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("WITH RECURSIVE", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task LongCountAsync_SingleOriginBeyondInspectionPage_PublishesOnlyCompleteClosure(
        string target,
        bool restricted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await SeedStarAsync(context, 129, true, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (restricted)
        {
            await context.Database.ExecuteSqlRawAsync(
                MariaDbTarget.Resolve(target)
                    .IsMariaDb
                    ? "SET SESSION max_recursive_iterations = 1"
                    : "SET SESSION cte_max_recursion_depth = 1",
                cancellationToken);
        }

        using var observation = database.Probe.Observe();

        // Act
        var count = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachableFrom(1)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(130, count);
        Assert.Equal(
            MariaDbTarget.Resolve(target)
                .IsMariaDb
            && !restricted,
            database.Probe.Commands.Any(command => command.Sql.Contains("FROM dg_walk", StringComparison.Ordinal)
                && command.Sql.Contains("GROUP BY dg_origin", StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_PrimaryPrefix_UsesAnIndexedFrontier(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await SeedStarAsync(context, 129, true, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var reached = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .CanReachAsync(1, 3, cancellationToken: cancellationToken);

        // Assert
        Assert.True(reached);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("FORCE INDEX (`PRIMARY`)", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LongCountAsync_ConcurrentRemoval_PreservesTheBoundReadView(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await SeedStarAsync(context, 129, true, cancellationToken);
        context.Add(new NativeGraphInstance { Id = 8 });
        context.Add(
            new NativeNode
            {
                GraphId = 8,
                Id = 132,
                Enabled = true,
            });

        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        _ = await context
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        await using var writer = database.CreateContext();
        await writer
            .Set<NativeEdge>()
            .Where(edge => edge.FromId == 3)
            .ExecuteDeleteAsync(cancellationToken);

        // Act
        var count = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachableFrom(1)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(130, count);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ToListAsync_ScopedPrimaryNodes_UsesOnlyTheBoundGraph(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await SeedStarAsync(context, 129, true, cancellationToken);
        context.Add(new NativeGraphInstance { Id = 8 });
        context.Add(
            new NativeNode
            {
                GraphId = 8,
                Id = 132,
                Enabled = true,
            });

        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        _ = await context
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        await using var writer = database.CreateContext();
        writer.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 133,
                Enabled = true,
            });

        await writer.SaveChangesAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var keys = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            Enumerable
                .Range(1, 131)
                .Select(key => (long)key),
            keys
                .Select(node => node.Key)
                .Order());

        Assert.All(keys, node => Assert.Equal(7, node.Graph.Key));
        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("INSERT INTO", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ToListAsync_WideTerminalFrontier_RetainsFullDirectReferences(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await SeedStarAsync(context, 135, false, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var connections = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachableFrom(4)
            .SelectConnections()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            Enumerable
                .Range(5, 133)
                .Select(key => (long)key),
            connections
                .Select(connection => connection.Node.Key)
                .Order());

        Assert.All(
            connections,
            connection =>
            {
                Assert.True(connection.IsDirect);
                Assert.Equal(7, connection.Node.Graph.Key);
            });

        if (MariaDbTarget.Resolve(target)
            .IsMariaDb)
        {
            Assert.DoesNotContain(
                database.Probe.Commands,
                command =>
                    command.Sql.Contains("WITH RECURSIVE", StringComparison.Ordinal));
        }
    }

    private static async Task SeedStarAsync(
        NativeContext context,
        int size,
        bool extend,
        CancellationToken cancellationToken
    )
    {
        context.Add(new NativeGraphInstance { Id = 7 });

        for (long key = 1; key <= size + 2; key++)
        {
            context.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = key,
                    Enabled = true,
                });

            if (key > 4)
            {
                context.Add(
                    new NativeEdge
                    {
                        GraphId = 7,
                        FromId = 4,
                        ToId = key,
                        Enabled = true,
                    });
            }
        }

        context.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                Enabled = true,
            });

        context.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 2,
                ToId = 3,
                Enabled = true,
            });

        if (extend)
        {
            // WHY: The third step reaches the entire star. A shallow plan must not publish the prefix.
            context.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 3,
                    ToId = 4,
                    Enabled = true,
                });
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<NativeNode>()
            .HasKey(node => new
            {
                node.GraphId,
                node.Id,
            });

        model
            .Entity<NativeNode>()
            .Ignore(node => node.StorageId);

        model
            .Entity<NativeEdge>()
            .HasKey(edge => new
            {
                edge.GraphId,
                edge.FromId,
                edge.ToId,
            });

        model
            .Entity<NativeEdge>()
            .Ignore(edge => edge.StorageId);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_SelectedOrigins_UsesOnlyCompleteRecursion(
        string target,
        bool restricted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });

        for (long key = 1; key <= 4; key++)
        {
            context.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = key,
                    Enabled = true,
                });

            context.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = key,
                    ToId = key % 4 + 1,
                    Enabled = true,
                });
        }

        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (restricted)
        {
            await context.Database.ExecuteSqlRawAsync(
                MariaDbTarget.Resolve(target)
                    .IsMariaDb
                    ? "SET SESSION max_recursive_iterations = 1"
                    : "SET SESSION cte_max_recursion_depth = 1",
                cancellationToken);
        }

        using var observation = database.Probe.Observe();

        // Act
        var pairs = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ConnectionsFrom(node => node.Key == 1)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(4, pairs.Count);
        Assert.Contains(pairs, pair => pair.Target.Key == 1 && !pair.IsDirect);
        Assert.Equal(
            2,
            Assert.Single(pairs, pair => pair.IsDirect)
                .Target.Key);

        Assert.Equal(
            !restricted,
            database.Probe.Commands.Any(command => command.Sql.Contains("WITH RECURSIVE", StringComparison.Ordinal)));
    }
}
