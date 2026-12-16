namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Verifies cyclic self pairs of reachability deltas on every selected MariaDB and MySQL server, with and without a
/// maintained adjacency and with the public default and both comparison captures.
/// </summary>
public sealed class GraphCyclicSelfPairDeltaTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphCyclicSelfPairDeltaTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Combines each target and adjacency mode with the default and both comparison captures.</summary>
    public static TheoryData<string, bool, bool?> Cases
    {
        get
        {
            var data = new TheoryData<string, bool, bool?>();

            foreach (var target in MariaDbTarget.Selected())
            {
                foreach (var adjacency in new[] { false, true })
                {
                    data.Add(target.Alias, adjacency, null);
                    data.Add(target.Alias, adjacency, false);
                    data.Add(target.Alias, adjacency, true);
                }
            }

            return data;
        }
    }

    /// <summary>Exercises the normal snapshot plan and an insufficient MariaDB recursion limit.</summary>
    public static TheoryData<string, bool, bool?, bool> SnapshotCases
    {
        get
        {
            var data = new TheoryData<string, bool, bool?, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                foreach (var adjacency in new[] { false, true })
                {
                    data.Add(target.Alias, adjacency, null, false);
                    data.Add(target.Alias, adjacency, false, false);
                    data.Add(target.Alias, adjacency, true, false);

                    if (target.IsMariaDb)
                    {
                        data.Add(target.Alias, adjacency, null, true);
                    }
                }
            }

            return data;
        }
    }

    /// <summary>Checks two reverse hops, parallel edges, an alternate path and an unrelated component.</summary>
    [Theory]
    [MemberData(nameof(SnapshotCases))]
    public async Task ExecuteAsync_MixedGroup_FindsChangedPairsThroughUnchangedPrefixes(
        string target,
        bool adjacency,
        bool? reconstruct,
        bool restricted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(
            host,
            adjacency,
            cancellationToken,
            (11, 1, 2),
            (12, 2, 3),
            (13, 3, 4),
            (14, 3, 4),
            (15, 5, 6),
            (16, 2, 4));

        if (restricted)
        {
            await host.Database.ExecuteSqlRawAsync("SET SESSION max_recursive_iterations = 1", cancellationToken);
        }

        using var observation = database.Probe.Observe();

        // Act
        var result = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            reconstruct,
            async (group, callbackCancellationToken) =>
            {
                await group
                    .Edge(13L)
                    .RemoveAsync(callbackCancellationToken);

                await group
                    .Edge(14L)
                    .RemoveAsync(callbackCancellationToken);

                await group.AddNamedEdgeAsync(17L, new EdgeInput<long>(3L, 1L), callbackCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.Equal([(1L, 1L), (2L, 1L), (2L, 2L), (3L, 1L), (3L, 2L), (3L, 3L)], result.Added);
        Assert.Empty(result.Removed);
        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(result);

        // WHY: An equivalent full closure passes the result oracle but expands the unrelated component.
        // Require one shared endpoint comparison and walks that start only at the changed sources: both in one
        // recursive statement, or one restricted seed query per snapshot.
        var commands = database.Probe.Commands;
        var comparisons = commands.Count(command => command.Sql.Contains("AS dg_changed", StringComparison.Ordinal));
        var seeds = commands.Count(command => command.Sql.Contains("WHERE EXISTS (", StringComparison.Ordinal)
            && command.Sql.Contains("AS dg_origin", StringComparison.Ordinal)
            && command.Sql.Contains("AS dg_edge", StringComparison.Ordinal));

        var recursive = reconstruct is null
            && !restricted
            && MariaDbTarget.Resolve(target)
                .IsMariaDb;

        // WHY: A maintained adjacency keeps the general capture, whose two snapshots close separately.
        var paired = recursive && !adjacency;
        Assert.Equal(
            recursive
                ? 1
                : 0,
            commands.Count(command => command.Sql.Contains("WITH RECURSIVE dg_sources", StringComparison.Ordinal)));

        Assert.Equal(
            paired
                ? 1
                : 0,
            commands.Count(command => command.Sql.Contains("FROM dg_old", StringComparison.Ordinal)
                && command.Sql.Contains("FROM dg_new", StringComparison.Ordinal)
                && command.Sql.Split("FROM dg_sources AS dg_origin")
                    .Length
                == 4));

        Assert.Equal(
            (recursive && !adjacency) || !recursive
                ? 0
                : 2,
            commands.Count(command => command.Sql.Contains("WITH RECURSIVE dg_snapshot", StringComparison.Ordinal)));

        Assert.Equal(
            reconstruct is null
                ? 1
                : 0,
            comparisons);

        Assert.Equal(
            reconstruct is null && !paired
                ? 2
                : 0,
            seeds);
    }

    /// <summary>
    /// Closing a two-cycle adds both self pairs and the back pair; opening it again removes the same pairs.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_ClosingAndOpeningATwoCycle_AddsAndThenRemovesBothSelfPairs(
        string target,
        bool adjacency,
        bool? reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(host, adjacency, cancellationToken, (21, 1, 2));

        // Act
        var close = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            reconstruct,
            async (group, callbackCancellationToken) => await group.AddNamedEdgeAsync(
                22L,
                new EdgeInput<long>(2L, 1L),
                callbackCancellationToken),
            cancellationToken);

        var open = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            reconstruct,
            async (group, callbackCancellationToken) => await group
                .Edge(22L)
                .RemoveAsync(callbackCancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal([(1L, 1L), (2L, 1L), (2L, 2L)], close.Added);
        Assert.Empty(close.Removed);
        Assert.Empty(open.Added);
        Assert.Equal([(1L, 1L), (2L, 1L), (2L, 2L)], open.Removed);
        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(close);
        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(open);
    }

    /// <summary>A self edge adds and removes its direct self pair and reports the edge as a direct change.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_AddingAndRemovingASelfEdge_ReportsTheSelfPairAndTheDirectChange(
        string target,
        bool adjacency,
        bool? reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(host, adjacency, cancellationToken);

        // Act
        var add = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            reconstruct,
            async (group, callbackCancellationToken) => await group.AddNamedEdgeAsync(
                31L,
                new EdgeInput<long>(3L, 3L),
                callbackCancellationToken),
            cancellationToken);

        var remove = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            reconstruct,
            async (group, callbackCancellationToken) => await group
                .Edge(31L)
                .RemoveAsync(callbackCancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal([(3L, 3L)], add.Added);
        Assert.Empty(add.Removed);
        Assert.Equal([(GraphDirectEdgeChangeKind.Added, 31L, 3L, 3L)], add.Direct);
        Assert.Empty(remove.Added);
        Assert.Equal([(3L, 3L)], remove.Removed);
        Assert.Equal([(GraphDirectEdgeChangeKind.Removed, 31L, 3L, 3L)], remove.Direct);
        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(add);
        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(remove);
    }

    /// <summary>A self edge on a node that already lies on a cycle changes no pair and reports only the edge.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_SelfEdgeOnAnExistingCycle_ReportsOnlyTheDirectChange(
        string target,
        bool adjacency,
        bool? reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(host, adjacency, cancellationToken, (41, 1, 2), (42, 2, 1));

        // Act
        var observation = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            reconstruct,
            async (group, callbackCancellationToken) => await group.AddNamedEdgeAsync(
                43L,
                new EdgeInput<long>(1L, 1L),
                callbackCancellationToken),
            cancellationToken);

        // Assert
        Assert.Empty(observation.Added);
        Assert.Empty(observation.Removed);
        Assert.Equal([(GraphDirectEdgeChangeKind.Added, 43L, 1L, 1L)], observation.Direct);
        Assert.Contains((1L, 1L), observation.Before);
        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(observation);
    }

    /// <summary>Removing a shortcut of a cycle that stays closed changes no pair.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_RemovingAnAlternativePathOfACycle_ReportsNoDelta(
        string target,
        bool adjacency,
        bool? reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(
            host,
            adjacency,
            cancellationToken,
            (51, 1, 2),
            (52, 2, 3),
            (53, 3, 1),
            (54, 1, 3));

        // Act
        var observation = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            reconstruct,
            async (group, callbackCancellationToken) => await group
                .Edge(54L)
                .RemoveAsync(callbackCancellationToken),
            cancellationToken);

        // Assert
        Assert.Empty(observation.Added);
        Assert.Empty(observation.Removed);
        Assert.Equal([(GraphDirectEdgeChangeKind.Removed, 54L, 1L, 3L)], observation.Direct);
        Assert.Contains((3L, 3L), observation.After);
        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(observation);
    }

    /// <summary>An acyclic edge adds no self pair, and an isolated node never pairs with itself.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_AcyclicEdgeBesideAnIsolatedNode_ReportsNoSelfPair(
        string target,
        bool adjacency,
        bool? reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(host, adjacency, cancellationToken);

        // Act
        var observation = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            reconstruct,
            async (group, callbackCancellationToken) => await group.AddNamedEdgeAsync(
                61L,
                new EdgeInput<long>(4L, 5L),
                callbackCancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal([(4L, 5L)], observation.Added);
        Assert.Empty(observation.Removed);
        Assert.Empty(observation.Before);
        Assert.Equal([(4L, 5L)], observation.After);
        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(observation);
    }

    /// <summary>Closing and opening the same cycle in one atomic group yields an empty net delta.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_ClosingAndOpeningACycleInOneGroup_ReportsAnEmptyNetDelta(
        string target,
        bool adjacency,
        bool? reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(host, adjacency, cancellationToken, (71, 1, 2));

        // Act
        var observation = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            reconstruct,
            async (group, callbackCancellationToken) =>
            {
                await group.AddNamedEdgeAsync(72L, new EdgeInput<long>(2L, 1L), callbackCancellationToken);
                await group
                    .Edge(72L)
                    .RemoveAsync(callbackCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.Empty(observation.Added);
        Assert.Empty(observation.Removed);
        Assert.Equal(observation.Before, observation.After);
        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(observation);
    }

    /// <summary>Source and target filters keep only the selected cyclic self pair.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_SourceAndTargetFilters_KeepTheSelectedCyclicSelfPair(
        string target,
        bool adjacency,
        bool? reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(host, adjacency, cancellationToken, (81, 1, 2));

        // Act
        var observation = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            reconstruct,
            async (group, callbackCancellationToken) => await group.AddNamedEdgeAsync(
                82L,
                new EdgeInput<long>(2L, 1L),
                callbackCancellationToken),
            cancellationToken,
            delta => delta
                .Sources(node => node.Key == 2L)
                .Targets(node => node.Key == 2L));

        // Assert
        Assert.Equal([(2L, 2L)], observation.Added);
        Assert.Empty(observation.Removed);
    }

    /// <summary>Rejects a delta that combines every self pair with only cyclic self pairs, in either order.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task IncludingCyclicSelfPairs_CombinedWithIncludingSelfPairs_ThrowsInvalidOperationException(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency: false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        var request = GraphCyclicSelfPairDeltaScenario.Request(host);

        // Act
        var cyclicFirst = Record.Exception(() => request
            .IncludingCyclicSelfPairs()
            .IncludingSelfPairs());

        var everyFirst = Record.Exception(() => request
            .IncludingSelfPairs()
            .IncludingCyclicSelfPairs());

        var repeated = Record.Exception(() => request
            .IncludingCyclicSelfPairs()
            .IncludingCyclicSelfPairs());

        // Assert
        Assert.IsType<InvalidOperationException>(cyclicFirst);
        Assert.IsType<InvalidOperationException>(everyFirst);
        Assert.Null(repeated);
    }

    private static void Configure(
        ModelBuilder model,
        bool adjacency
    )
    {
        GraphCyclicSelfPairDeltaScenario.Configure(model, adjacency);
        model
            .Entity<GraphScaleInstance>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<GraphScaleNode>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<GraphScaleEdge>()
            .UseStorageEngine("InnoDB");
    }
}
