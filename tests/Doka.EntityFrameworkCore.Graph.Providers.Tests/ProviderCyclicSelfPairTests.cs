namespace Doka.Graph.Providers.Tests;

/// <summary>Verifies connection pairs that include a self pair only for a path of at least one edge.</summary>
public sealed partial class ProviderCyclicSelfPairTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderCyclicSelfPairTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Combines every selected native target with both existential strategies.</summary>
    public static IEnumerable<TheoryDataRow<string, bool>> Cases() => ProviderSetCandidateTests.Cases();

    /// <summary>
    /// Returns reverse pairs with a self pair for a cycle without a self edge, a direct self pair for a self edge, and
    /// none for an isolated target.
    /// </summary>
    /// <param name="target">The native database target.</param>
    /// <param name="candidate">Whether the query uses the common reverse existential strategy.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_ConnectionsTo_ReturnsSelfPairsOnlyForPathsBackToTheTarget(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var scope = Scope(host, candidate);

        // Act
        var cycle = await scope
            .ConnectionsTo(node => node.Key == 2)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken);

        var selfEdge = await scope
            .ConnectionsTo(node => node.Key == 4)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken);

        var isolated = await scope
            .ConnectionsTo(node => node.Key == 6)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken);

        var both = await scope
            .ConnectionsTo(node => node.Key == 2 || node.Key == 4)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal([(1L, 2L, true), (2L, 2L, false), (3L, 2L, true)], Shape(cycle));
        Assert.Equal([(4L, 4L, true), (5L, 4L, true)], Shape(selfEdge));
        Assert.Empty(isolated);
        Assert.Equal([(1L, 2L, true), (2L, 2L, false), (3L, 2L, true), (4L, 4L, true), (5L, 4L, true)], Shape(both));
    }

    /// <summary>Returns forward pairs with the same cyclic self pairs and one pair for parallel edges.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="candidate">Whether the query uses the common reverse existential strategy.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_ConnectionsFrom_ReturnsSelfPairsOnlyForPathsBackToTheSource(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var scope = Scope(host, candidate);

        // Act
        var pairs = await scope
            .ConnectionsFrom(_ => true)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken);

        var origins = await scope
            .Host(host.Nodes.AsNoTracking())
            .GraphWhereExists(
                scope
                    .ConnectionsFrom(_ => true)
                    .IncludingCyclicSelfPairs()
                    .Where(pair => pair.Source.Key == pair.Target.Key),
                (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            [
                (1L, 2L, true),
                (1L, 3L, false),
                (2L, 2L, false),
                (2L, 3L, true),
                (3L, 2L, true),
                (3L, 3L, false),
                (4L, 4L, true),
                (4L, 5L, true),
                (5L, 4L, true),
                (5L, 5L, false),
            ],
            Shape(pairs));

        Assert.Equal(new long[] { 2, 3, 4, 5 }, origins.Order());
    }

    /// <summary>Keeps the existing self-pair behavior without the cyclic modifier.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="candidate">Whether the query uses the common reverse existential strategy.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_WithoutCyclicModifier_KeepsExcludedAndEverySelfPair(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var scope = Scope(host, candidate);

        // Act
        var excluded = await scope
            .ConnectionsTo(node => node.Key == 2 || node.Key == 6)
            .ToListAsync(cancellationToken);

        var every = await scope
            .ConnectionsTo(node => node.Key == 2 || node.Key == 6)
            .IncludingSelfPairs()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal([(1L, 2L, true), (3L, 2L, true)], Shape(excluded));
        Assert.Equal([(1L, 2L, true), (2L, 2L, false), (3L, 2L, true), (6L, 6L, false)], Shape(every));
    }

    /// <summary>Rejects a query that combines every self pair with only cyclic self pairs, in either order.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="candidate">Whether the query uses the common reverse existential strategy.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task IncludingCyclicSelfPairs_CombinedWithIncludingSelfPairs_ThrowsInvalidOperationException(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        var connections = Scope(host, candidate)
            .ConnectionsTo(node => node.Key == 2);

        // Act
        var cyclicFirst = Record.Exception(() => connections
            .IncludingCyclicSelfPairs()
            .IncludingSelfPairs());

        var everyFirst = Record.Exception(() => connections
            .IncludingSelfPairs()
            .IncludingCyclicSelfPairs());

        var repeated = Record.Exception(() => connections
            .IncludingCyclicSelfPairs()
            .IncludingCyclicSelfPairs());

        // Assert
        Assert.IsType<InvalidOperationException>(cyclicFirst);
        Assert.IsType<InvalidOperationException>(everyFirst);
        Assert.Null(repeated);
    }

    private static (long Source, long Target, bool Direct)[] Shape(
        IEnumerable<GraphConnectionPair<long, long>> pairs
    ) => pairs
        .Select(pair => (pair.Source.Key, pair.Target.Key, pair.IsDirect))
        .Order()
        .ToArray();

    // WHY: 1 -> 2 twice (parallel edges), 2 -> 3 -> 2 (cycle without a self edge), 4 -> 4 (self edge),
    // 4 -> 5 -> 4 (cycle through a self-edged node), 6 isolated.
    private static Task SeedAsync(
        ProviderContext host,
        CancellationToken cancellationToken
    ) => ProviderSeed.InitializeAsync(
        host,
        cancellationToken,
        ProviderSeed.Edge(11, 1, 2),
        ProviderSeed.Edge(12, 1, 2),
        ProviderSeed.Edge(13, 2, 3),
        ProviderSeed.Edge(14, 3, 2),
        ProviderSeed.Edge(15, 4, 4),
        ProviderSeed.Edge(16, 4, 5),
        ProviderSeed.Edge(17, 5, 4));

    private static GraphScope<long, long, long> Scope(
        ProviderContext host,
        bool candidate
    ) => ProviderSeed
        .Scope(host)
        .WithQueryOptions(
            new GraphQueryOptions
            {
                Algorithms = new GraphAlgorithmOptions
                {
                    ExistentialStrategy = candidate
                        ? GraphExistentialStrategy.CommonReverse
                        : GraphExistentialStrategy.PairRelation,
                },
            });
}
