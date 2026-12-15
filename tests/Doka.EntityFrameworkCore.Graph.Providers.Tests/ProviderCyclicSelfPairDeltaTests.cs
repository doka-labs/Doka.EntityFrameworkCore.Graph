namespace Doka.Graph.Providers.Tests;

/// <summary>
/// Verifies cyclic self pairs of reachability deltas on every selected native target, with and without a maintained
/// adjacency and with the public default and both comparison captures.
/// </summary>
public sealed class ProviderCyclicSelfPairDeltaTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderCyclicSelfPairDeltaTests(
        ProviderDatabaseFixture fixture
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

            foreach (var target in ProviderTarget.Selected())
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

    /// <summary>Provides the native engines that support deduplicating recursive closure.</summary>
    public static IEnumerable<TheoryDataRow<string>> RecursiveTargets => ProviderTarget
        .Selected()
        .Where(target => target.IsPostgres || target.IsSqlite)
        .Select(target => new TheoryDataRow<string>(target.Alias));

    /// <summary>Executes each callback on both the full comparison and image journal paths.</summary>
    public static IEnumerable<TheoryDataRow<string, bool>> ImageTargets => ProviderTarget
        .Selected()
        .SelectMany(target => new[]
        {
            new TheoryDataRow<string, bool>(target.Alias, false),
            new TheoryDataRow<string, bool>(target.Alias, true),
        });

    /// <summary>Longer positive paths in one page must not introduce commands for each additional hop.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(RecursiveTargets))]
    public async Task ExecuteAsync_DifferentCycleDepth_KeepsNativeCommandCount(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        await using var host = database.CreateContext<PlainContext>(
            options => new PlainContext(options),
            sharedConnection: probe.Connection);

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(
            host,
            false,
            cancellationToken,
            (11, 1, 2),
            (12, 2, 3),
            (13, 3, 4),
            (14, 5, 6));

        // Act
        var shortCycle = await CloseAsync(host, probe, 15, 6, 5, cancellationToken);
        var longCycle = await CloseAsync(host, probe, 16, 4, 1, cancellationToken);

        // Assert
        Assert.Equal(3, shortCycle.Added);
        Assert.Equal(10, longCycle.Added);
        Assert.True(shortCycle.Commands > 0);
        Assert.Equal(shortCycle.Commands, longCycle.Commands);
    }

    /// <summary>Unrelated parallel edges must not add Host pages to an unrestricted delta.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(RecursiveTargets))]
    public async Task ExecuteAsync_ParallelEdgesBeyondPageSize_KeepsNativeCommandCount(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        await using var host = database.CreateContext<PlainContext>(
            options => new PlainContext(options),
            sharedConnection: probe.Connection);

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(host, false, cancellationToken, (11, 1, 2), (12, 3, 4));

        var baseline = await CloseAsync(host, probe, 13, 2, 1, cancellationToken);

        host.AddRange(
            Enumerable
                .Range(1, 260)
                .Select(id => new GraphScaleEdge
                {
                    GraphId = GraphCyclicSelfPairDeltaScenario.Instance,
                    Id = id + 20,
                    Source = 5,
                    Target = 6,
                }));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();

        // Act
        var result = await CloseAsync(host, probe, 14, 4, 3, cancellationToken);

        // Assert
        Assert.Equal(3, result.Added);
        Assert.Equal(3, baseline.Added);
        Assert.True(baseline.Commands > 0);
        Assert.Equal(baseline.Commands, result.Commands);
    }

    /// <summary>Changes invisible to row-level delete triggers still affect the net reachability relation.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(RecursiveTargets))]
    public async Task ExecuteAsync_IndirectDeletionInImageJournal_ReportsLostPaths(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<JournalContext>(options => new JournalContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var sqlite = host.Database.IsSqlite();
        if (sqlite)
        {
            await host.Database.ExecuteSqlRawAsync("PRAGMA recursive_triggers = OFF", cancellationToken);
        }

        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(host, false, cancellationToken, (11, 1, 2), (12, 2, 3));

        // Act
        var result = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            null,
            (_, writeCancellationToken) => sqlite
                ? host.Database.ExecuteSqlRawAsync(
                    """
                    INSERT OR REPLACE INTO "CyclicEdges" ("GraphId", "Id", "Source", "Target", "Payload")
                    VALUES (1, 12, 4, 5, 'replacement')
                    """,
                    writeCancellationToken)
                : host.Database.ExecuteSqlRawAsync("""TRUNCATE TABLE "CyclicEdges" """, writeCancellationToken),
            cancellationToken);

        // Assert
        if (sqlite)
        {
            Assert.Equal([(1L, 3L), (2L, 3L)], result.Removed);
            Assert.Equal([(4L, 5L)], result.Added);
        }
        else
        {
            Assert.Equal([(1L, 2L), (1L, 3L), (2L, 3L)], result.Removed);
            Assert.Empty(result.Added);
        }

        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(result);
    }

    /// <summary>A callback can change the endpoint relation outside the reported direct writes.</summary>
    [Theory]
    [MemberData(nameof(ImageTargets))]
    public async Task ExecuteAsync_UntrackedRemovalAndParallelEdge_ReportsOnlyTheLostPath(
        string target,
        bool journal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = journal
            ? database.CreateContext<JournalContext>(options => new JournalContext(options))
            : CreateContext(database, adjacency: false);

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(
            host,
            false,
            cancellationToken,
            (11, 1, 2),
            (12, 1, 2),
            (13, 2, 3));

        // Act
        var result = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            null,
            async (group, callbackCancellationToken) =>
            {
                await group
                    .Edge(11L)
                    .RemoveAsync(callbackCancellationToken);

                await host
                    .Set<GraphScaleEdge>()
                    .Where(edge => edge.GraphId == GraphCyclicSelfPairDeltaScenario.Instance && edge.Id == 13L)
                    .ExecuteDeleteAsync(callbackCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.Empty(result.Added);
        Assert.Equal([(1L, 3L), (2L, 3L)], result.Removed);
        GraphCyclicSelfPairDeltaScenario.AssertMatchesReference(result);
    }

    /// <summary>Checks two reverse hops, parallel edges, an alternate path and an unrelated component.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_MixedGroup_FindsChangedPairsThroughUnchangedPrefixes(
        string target,
        bool adjacency,
        bool? reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = CreateContext(database, adjacency);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = CreateContext(database, adjacency);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = CreateContext(database, adjacency);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = CreateContext(database, adjacency);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = CreateContext(database, adjacency);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = CreateContext(database, adjacency);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = CreateContext(database, adjacency);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = CreateContext(database, adjacency);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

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
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task IncludingCyclicSelfPairs_CombinedWithIncludingSelfPairs_ThrowsInvalidOperationException(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = CreateContext(database, adjacency: false);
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

    private static async Task<(int Added, long Commands)> CloseAsync(
        DbContext host,
        ProviderNativeCommandProbe probe,
        long id,
        long source,
        long target,
        CancellationToken cancellationToken
    )
    {
        var writer = host
            .Graph<GraphCyclicDeltaAccess>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var delta = writer
            .ReachabilityDelta()
            .IncludingCyclicSelfPairs();

        var added = 0;
        var before = probe.Capture();
        await writer
            .WithReachabilityDelta(delta)
            .ExecuteAsync(
                async (group, writeCancellationToken) => await group.AddNamedEdgeAsync(
                    id,
                    new EdgeInput<long>(source, target),
                    writeCancellationToken),
                async (effects, readCancellationToken)
                    => added = (await effects.Reachability!.Added.ToListAsync(readCancellationToken)).Count,
                cancellationToken);

        return (added, probe
            .Capture()
            .Since(before)
            .Starts);
    }

    private static DbContext CreateContext(
        ProviderDatabase database,
        bool adjacency
    ) => adjacency
        ? database.CreateContext<AdjacencyContext>(options => new AdjacencyContext(options))
        : database.CreateContext<PlainContext>(options => new PlainContext(options));

    private sealed class JournalContext : DbContext
    {
        public JournalContext(
            DbContextOptions<JournalContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            GraphCyclicSelfPairDeltaScenario.Configure(model, adjacency: false);
            model.HasGraph<GraphCyclicDeltaAccess>(graph => graph.PreferChangeJournal());
        }
    }

    private sealed class PlainContext : DbContext
    {
        public PlainContext(
            DbContextOptions<PlainContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => GraphCyclicSelfPairDeltaScenario.Configure(model, adjacency: false);
    }

    private sealed class AdjacencyContext : DbContext
    {
        public AdjacencyContext(
            DbContextOptions<AdjacencyContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => GraphCyclicSelfPairDeltaScenario.Configure(model, adjacency: true);
    }
}
