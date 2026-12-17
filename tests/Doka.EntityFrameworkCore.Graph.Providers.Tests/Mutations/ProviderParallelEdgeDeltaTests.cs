namespace Doka.Graph.Providers.Tests;

/// <summary>Verifies the set-based delta capture of a multigraph whose keys are unique across all instances.</summary>
public sealed class ProviderParallelEdgeDeltaTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderParallelEdgeDeltaTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Unrelated origins must not add a page read per 128 frontier rows.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_ManyUnrelatedOrigins_KeepsNativeCommandCount(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        await using var host = database.CreateContext<GlobalKeyContext>(
            options => new GlobalKeyContext(options),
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
            (13, 2, 3),
            (14, 4, 5),
            (15, 5, 6),
            (16, 5, 6));

        var small = await RemoveAsync(host, probe, 12, 13, cancellationToken);
        await AddUnrelatedAsync(host, 600, cancellationToken);

        // Act
        var large = await RemoveAsync(host, probe, 15, 16, cancellationToken);

        // Assert
        Assert.Equal([(1L, 3L), (2L, 3L)], small.Removed);
        Assert.Equal([(4L, 6L), (5L, 6L)], large.Removed);
        Assert.True(small.Commands > 0);
        Assert.Equal(small.Commands, large.Commands);
    }

    /// <summary>A surviving parallel edge keeps its endpoint pair reachable.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_OneOfTwoParallelEdgesRemoved_ReportsNoChange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<GlobalKeyContext>(options => new GlobalKeyContext(options));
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
            (13, 2, 3));

        // Act
        var result = await GraphCyclicSelfPairDeltaScenario.CaptureAsync(
            host,
            null,
            async (group, writeCancellationToken) => await group
                .Edge(12L)
                .RemoveAsync(writeCancellationToken),
            cancellationToken);

        // Assert
        Assert.Empty(result.Added);
        Assert.Empty(result.Removed);
    }

    /// <summary>Parallel, moved and removed named edges of one save must match an independent closure.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_MovedAndParallelEdges_ReportsTheExactClosureDifference(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<GlobalKeyContext>(options => new GlobalKeyContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await GraphCyclicSelfPairDeltaScenario.PrepareAsync(host, false, cancellationToken);
        var random = new Random(20261216);
        SortedDictionary<long, (long Source, long Target)> edges = [];
        List<string> expected = [];
        List<string> actual = [];

        // Act
        for (var round = 0; round < 40; round++)
        {
            var before = Closure(edges.Values);

            for (var change = 0; change < random.Next(1, 5); change++)
            {
                var id = random.Next(1, 13);
                var pair = ((long)random.Next(1, 7), (long)random.Next(1, 7));
                var tracked = await host
                    .Set<GraphScaleEdge>()
                    .FindAsync([(long)id], cancellationToken);

                if (tracked is null)
                {
                    host.Add(
                        new GraphScaleEdge
                        {
                            GraphId = GraphCyclicSelfPairDeltaScenario.Instance,
                            Id = id,
                            Source = pair.Item1,
                            Target = pair.Item2,
                        });

                    edges[id] = pair;
                }
                else if (random.Next(2) == 0
                    && host.Entry(tracked)
                        .State is not EntityState.Deleted)
                {
                    host.Remove(tracked);
                    edges.Remove(id);
                }
                else if (host.Entry(tracked)
                        .State is EntityState.Unchanged or EntityState.Modified)
                {
                    (tracked.Source, tracked.Target) = pair;
                    edges[id] = pair;
                }
            }

            var after = Closure(edges.Values);
            expected.Add(Describe(after.Except(before), before.Except(after)));
            actual.Add(await SaveAsync(host, cancellationToken));
            host.ChangeTracker.Clear();
        }

        // Assert
        Assert.Equal(expected, actual);
    }

    private static string Describe(
        IEnumerable<(long, long)> added,
        IEnumerable<(long, long)> removed
    ) => $"+{string.Join(' ', added.Order())} -{string.Join(' ', removed.Order())}";

    private static async Task<string> SaveAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        var writer = host
            .Graph<GraphCyclicDeltaAccess>()
            .InGraph(GraphCyclicSelfPairDeltaScenario.Instance)
            .Structural()
            .Mutations();

        var result = string.Empty;
        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .IncludingCyclicSelfPairs())
            .SaveChangesAsync(
                host.SaveChangesAsync,
                async (effects, readToken) => result = Describe(
                    Pairs(await effects.Reachability!.Added.ToListAsync(readToken)),
                    Pairs(await effects.Reachability.Removed.ToListAsync(readToken))),
                cancellationToken);

        return result;

        static IEnumerable<(long, long)> Pairs(
            IEnumerable<GraphReachabilityChange<long, long>> changes
        ) => changes.Select(change => (change.Source.Key, change.Target.Key));
    }

    /// <summary>Computes every positive path independently of the database.</summary>
    private static HashSet<(long Source, long Target)> Closure(
        IEnumerable<(long Source, long Target)> edges
    )
    {
        var pairs = edges.ToHashSet();

        while (true)
        {
            var next = pairs
                .SelectMany(pair => pairs
                    .Where(step => step.Source == pair.Target)
                    .Select(step => (pair.Source, step.Target)))
                .Where(pair => !pairs.Contains(pair))
                .ToArray();

            if (next.Length == 0)
            {
                return pairs;
            }

            pairs.UnionWith(next);
        }
    }

    private static async Task AddUnrelatedAsync(
        DbContext host,
        int count,
        CancellationToken cancellationToken
    )
    {
        for (var index = 0; index < count; index++)
        {
            var source = 1000L + 2 * index;
            host.AddRange(Node(source), Node(source + 1));
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.AddRange(
            Enumerable
                .Range(0, count)
                .Select(index => new GraphScaleEdge
                {
                    GraphId = GraphCyclicSelfPairDeltaScenario.Instance,
                    Id = 1000L + index,
                    Source = 1000L + 2 * index,
                    Target = 1001L + 2 * index,
                }));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();

        static GraphScaleNode Node(
            long id
        ) => new()
        {
            GraphId = GraphCyclicSelfPairDeltaScenario.Instance,
            Id = id,
        };
    }

    private static async Task<(IReadOnlyList<(long, long)> Removed, long Commands)> RemoveAsync(
        DbContext host,
        ProviderNativeCommandProbe probe,
        long first,
        long second,
        CancellationToken cancellationToken
    )
    {
        var writer = host
            .Graph<GraphCyclicDeltaAccess>()
            .InGraph(GraphCyclicSelfPairDeltaScenario.Instance)
            .Structural()
            .Mutations();

        List<(long, long)> removed = [];
        var before = probe.Capture();
        await writer
            .WithReachabilityDelta(writer.ReachabilityDelta())
            .ExecuteAsync(
                async (group, writeCancellationToken) =>
                {
                    await group
                        .Edge(first)
                        .RemoveAsync(writeCancellationToken);

                    await group
                        .Edge(second)
                        .RemoveAsync(writeCancellationToken);
                },
                async (effects, readCancellationToken) => removed =
                    (await effects.Reachability!.Removed.ToListAsync(readCancellationToken))
                    .Select(change => (change.Source.Key, change.Target.Key))
                    .Order()
                    .ToList(),
                cancellationToken);

        return (removed, probe
            .Capture()
            .Since(before)
            .Starts);
    }

    private sealed class GlobalKeyContext : DbContext
    {
        public GlobalKeyContext(
            DbContextOptions<GlobalKeyContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => GraphCyclicSelfPairDeltaScenario.Configure(model, adjacency: false, globalKeys: true);
    }
}
