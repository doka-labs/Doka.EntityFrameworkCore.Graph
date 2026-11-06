namespace Doka.Graph.Providers.Tests;

/// <summary>Consumes every structural result shape through public APIs on genuine native stores.</summary>
public sealed class ProviderQueryTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderQueryTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Preserves cyclic SCIM-style memberships, directness and origin-bearing reverse relations.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task DirectAndTransitiveSetsPreserveDirectionAndCanonicalIdentity(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            token,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 1, 3),
            ProviderSeed.Edge(14, 3, 4),
            ProviderSeed.Edge(15, 4, 1));

        await using var transaction = await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, token);
        var graph = ProviderSeed.Scope(host);

        // Act
        var nodes = await graph.Nodes.LongCountAsync(token);
        var edges = await graph.Edges.LongCountAsync(token);
        var direct = await graph
            .OutgoingNeighborsOf(1)
            .ToListAsync(token);

        var reached = await graph
            .ReachableFrom(1)
            .ToListAsync(token);

        var predecessors = await graph
            .ReachableTo(4)
            .ToListAsync(token);

        var pairOrigins = await graph
            .ConnectionsFrom(node => node.Key == 1)
            .ToListAsync(token);

        var multipleOrigins = await graph
            .ConnectionsFrom(node => node.Key == 1 || node.Key == 2)
            .ToListAsync(token);

        var reversePairs = await graph
            .ConnectionsTo(node => node.Key == 4)
            .ToListAsync(token);

        var connections = await graph
            .ReachableFrom(1)
            .SelectConnections()
            .ToListAsync(token);

        var incoming = await graph
            .IncomingOrientedEdgesOf(4)
            .ToListAsync(token);

        var union = await graph
            .ReachableFrom(new long[] { 1, 5 })
            .ToListAsync(token);

        // Assert
        Assert.Equal(6L, nodes);
        Assert.Equal(5L, edges);
        Assert.Equal(
            new long[] { 2, 3 },
            direct
                .Select(node => node.Key)
                .Order());

        Assert.Equal(
            new long[] { 2, 3, 4 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Equal(
            new long[] { 1, 2, 3 },
            predecessors
                .Select(node => node.Key)
                .Order());

        Assert.Equal(
            new long[] { 2, 3, 4 },
            pairOrigins
                .Select(pair => pair.Target.Key)
                .Order());

        Assert.All(pairOrigins, pair => Assert.Equal(1L, pair.Source.Key));
        Assert.Equal(6, multipleOrigins.Count);
        Assert.Equal(
            new long[] { 1, 2 },
            multipleOrigins
                .Select(pair => pair.Source.Key)
                .Distinct()
                .Order());

        Assert.Equal(
            new long[] { 1, 2, 3 },
            reversePairs
                .Select(pair => pair.Source.Key)
                .Order());

        Assert.All(reversePairs, pair => Assert.Equal(4L, pair.Target.Key));
        Assert.Equal(
            new long[] { 2, 3 },
            connections
                .Where(row => row.IsDirect)
                .Select(row => row.Node.Key)
                .Order());

        Assert.Equal(
            4L,
            Assert.Single(connections, row => !row.IsDirect)
                .Node.Key);

        Assert.Equal(
            new long[] { 12, 14 },
            incoming
                .Select(step => step.Edge.Key)
                .Order());

        Assert.All(
            incoming,
            step =>
            {
                Assert.True(step.IsReversed);
                Assert.Equal(4L, step.From.Key);
            });

        Assert.Equal(
            new long[] { 2, 3, 4 },
            union
                .Select(node => node.Key)
                .Order());

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Composes filters, Host relations, no-tracking entities and pages without a client predicate fallback.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RelationalCompositionAndOwnedSeekPositionsKeepExactCounts(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            token,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 1, 3));

        await using var transaction = await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, token);
        var graph = ProviderSeed.Scope(host);
        var reached = graph
            .ReachableFrom(1)
            .OrderBy(node => node.Key);

        // Act
        var first = await reached.ToPageAsync(new GraphPageRequest.Seek(null, SeekDirection.Forward, 2, true), token);
        var next = await reached.ToPageAsync(
            new GraphPageRequest.Seek(
                reached.ImportPosition(first.After!.Export()),
                SeekDirection.Forward,
                2),
            token);

        var previous = await reached.ToPageAsync(
            new GraphPageRequest.Seek(next.Before, SeekDirection.Backward, 2),
            token);

        var output = await graph
            .Host(host.Nodes.AsNoTracking())
            .GraphWhereExists(
                reached,
                (row, node) => row.Id == node.Key)
            .OrderByDescending(row => row.Id)
            .Select(row => row.Name)
            .ToListAsync(token);

        var entities = await graph
            .Nodes
            .Where(node => node.Key <= 2)
            .SelectEntities<ProviderNode>()
            .ToListAsync(token);

        var filtered = await reached
            .Where(node => node.Key == 4)
            .LongCountAsync(token);

        var countOnly = await reached.ToPageAsync(new GraphPageRequest.Offset(long.MaxValue, 0, true), token);

        // Assert
        Assert.Equal(new long[] { 2, 3 }, first.Items.Select(node => node.Key));
        Assert.Equal(3L, first.TotalCount);
        Assert.Equal(
            4L,
            Assert.Single(next.Items)
                .Key);

        Assert.Equal(new long[] { 2, 3 }, previous.Items.Select(node => node.Key));
        Assert.Equal(["node-4", "node-3", "node-2"], output);
        Assert.Equal(
            new long[] { 1, 2 },
            entities
                .Select(row => row.Id)
                .Order());

        Assert.Equal(1L, filtered);
        Assert.Empty(countOnly.Items);
        Assert.Equal(3L, countOnly.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Separates traversal admission from output filters and keeps detached path witnesses usable.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task StaticPathsAndTraversalConditionsUseTheSharedGraphSemantics(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            token,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 1, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, token);
        var graph = ProviderSeed.Scope(host);

        // Act
        var shortest = await graph
            .PathsBetween(1, 4)
            .ShortestAsync(token);

        var admitted = await graph
            .WhereTraversalEdges(edge => edge.Key != 13)
            .PathsBetween(1, 4)
            .ShortestAsync(token);

        var filtered = await graph
            .ReachableFrom(1)
            .Where(node => node.Key == 4)
            .ToListAsync(token);

        var unavailable = await graph
            .PathsBetween(5, 4)
            .FindAsync(token);

        var missing = await Record.ExceptionAsync(() => graph
            .PathsBetween(99, 4)
            .ShortestAsync(token));

        // Assert
        Assert.Equal(
            13L,
            Assert.Single(shortest.Path!)
                .Edge.Key);

        Assert.Equal(new long[] { 11, 12 }, admitted.Path!.Select(step => step.Edge.Key));
        Assert.Equal(
            4L,
            Assert.Single(filtered)
                .Key);

        Assert.Equal(GraphPathOutcome.NoRoute, unavailable.Outcome);
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(missing)
                .Role);

        Assert.Equal(
            13L,
            Assert.Single(shortest.Path!)
                .Edge.Key);

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Preserves each native NULL ordering through graph and Host projection seek boundaries.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task NativeNULLOrderSurvivesForwardAndBackwardSeekAfterProjection(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, token);
        var graph = ProviderSeed.Scope(host);
        var nodes = graph
            .Nodes
            .Select(node => new
            {
                node.Key,
                Rank = node.Key == 1
                    ? (long?)null
                    : node.Key,
            })
            .OrderBy(row => row.Rank);

        var hosts = graph
            .Host(host.Nodes.AsNoTracking())
            .GraphWhereExists(
                graph.Nodes,
                (row, node) => row.Id == node.Key)
            .Select(row => new
            {
                Key = row.Id,
                Rank = row.Id == 1
                    ? (long?)null
                    : row.Id,
            })
            .OrderBy(row => row.Rank);

        long[] expected = database.Target.IsPostgres
            ? [2, 3, 4, 5, 6, 1]
            : [1, 2, 3, 4, 5, 6];

        // Act
        var first = await nodes.ToPageAsync(new GraphPageRequest.Seek(null, SeekDirection.Forward, 2, true), token);
        var second = await nodes.ToPageAsync(new GraphPageRequest.Seek(first.After, SeekDirection.Forward, 2), token);
        var third = await nodes.ToPageAsync(new GraphPageRequest.Seek(second.After, SeekDirection.Forward, 2), token);
        var backward = await nodes.ToPageAsync(
            new GraphPageRequest.Seek(third.Before, SeekDirection.Backward, 2),
            token);

        var hostFirst = await hosts.ToPageAsync(new GraphPageRequest.Seek(null, SeekDirection.Forward, 2), token);
        var hostSecond = await hosts.ToPageAsync(
            new GraphPageRequest.Seek(hostFirst.After, SeekDirection.Forward, 2),
            token);

        var hostThird = await hosts.ToPageAsync(
            new GraphPageRequest.Seek(hostSecond.After, SeekDirection.Forward, 2),
            token);

        var hostBackward = await hosts.ToPageAsync(
            new GraphPageRequest.Seek(
                hostThird.Before,
                SeekDirection.Backward,
                2),
            token);

        // Assert
        Assert.Equal(
            expected,
            first
                .Items
                .Concat(second.Items)
                .Concat(third.Items)
                .Select(row => row.Key));

        Assert.Equal(6L, first.TotalCount);
        Assert.Equal(
            expected
                .Skip(2)
                .Take(2),
            backward.Items.Select(row => row.Key));

        Assert.Equal(
            expected,
            hostFirst
                .Items
                .Concat(hostSecond.Items)
                .Concat(hostThird.Items)
                .Select(row => row.Key));

        Assert.Equal(
            expected
                .Skip(2)
                .Take(2),
            hostBackward.Items.Select(row => row.Key));

        Assert.Empty(host.ChangeTracker.Entries());
    }
}
