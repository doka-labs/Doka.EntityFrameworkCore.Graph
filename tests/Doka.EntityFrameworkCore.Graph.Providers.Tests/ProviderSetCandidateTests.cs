namespace Doka.Graph.Providers.Tests;

/// <summary>Consumes qualified set candidates and their retained references on actual native stores.</summary>
public sealed class ProviderSetCandidateTests
{
    private static readonly int[] s_expectedProviderSetCandidate1 = [42, 42, 42];
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSetCandidateTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static IEnumerable<TheoryDataRow<string, bool>> Cases()
    {
        var targets = ProviderTarget.Selected();

        // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];

            yield return new TheoryDataRow<string, bool>(target.Alias, false);
            yield return new TheoryDataRow<string, bool>(target.Alias, true);
        }
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToPageAsync_IndexedBasis_KeepsCompletePagesCountsAndTwoWayPositions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var query = ProviderSeed
            .Scope(host)
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    Algorithms =
                        new GraphAlgorithmOptions { ResultBasisStrategy = GraphResultBasisStrategy.SharedIndexed },
                })
            .Nodes
            .Select(node => node.Key);

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken);
        var next = await query.ToPageAsync(new GraphPageRequest.Seek(first.After, SeekDirection.Forward, 2),
            cancellationToken);

        var previous = await query.ToPageAsync(
            new GraphPageRequest.Seek(
                next.Before,
                SeekDirection.Backward,
                2),
            cancellationToken);

        var empty = await query.ToPageAsync(new GraphPageRequest.Offset(100, 2, true), cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2 }, first.Items);
        Assert.Equal(new long[] { 3, 4 }, next.Items);
        Assert.Equal(first.Items, previous.Items);
        Assert.Empty(empty.Items);
        Assert.Equal(6L, first.TotalCount);
        Assert.Equal(6L, empty.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToPageAsync_OffPageNonTotalProjection_RetainsTheReferenceSuccess(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var query = Scope(host, candidate)
            .Nodes
            .Select(node => 1L / (node.Key - 6L));

        // Act
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1, true), cancellationToken);

        // Assert
        Assert.Equal(0L, Assert.Single(page.Items));
        Assert.Equal(6L, page.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_Common_ReverseExistencePreservesOriginsTargetsAndPerTargetSelfExclusion(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 2, 3),
            ProviderSeed.Edge(14, 3, 2),
            ProviderSeed.Edge(15, 5, 6),
            ProviderSeed.Edge(16, 6, 6));

        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var scope = Scope(host, candidate);
        var pairs = scope
            .ConnectionsFrom(node => node.Key <= 5)
            .Where(pair => pair.Target.Key == 4 || pair.Target.Key == 6);

        var multipleTargets = scope
            .ConnectionsFrom(node => node.Key <= 3)
            .Where(pair => pair.Target.Key == 2 || pair.Target.Key == 4);

        var hostQuery = scope.Host(host.Nodes.AsNoTracking());

        // Act
        var graphOutput = await scope
            .Nodes
            .WhereExists(pairs, (node, pair) => node.Key == pair.Source.Key)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var hostOutput = await hostQuery
            .GraphWhereExists(
                pairs,
                (row, pair) => row.Id == pair.Source.Key && row.Id > 1)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var selfUnion = await hostQuery
            .GraphWhereExists(
                multipleTargets,
                (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2, 3, 5 }, graphOutput.Order());
        Assert.Equal(new long[] { 2, 3, 5 }, hostOutput.Order());
        Assert.Equal(new long[] { 1, 2, 3 }, selfUnion.Order());
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_ThreeTargetConvergenceReducesOnlyExistenceAnd_PreservesAllElevenRealPairs(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 3),
            ProviderSeed.Edge(13, 3, 4),
            ProviderSeed.Edge(14, 2, 5),
            ProviderSeed.Edge(15, 5, 6),
            ProviderSeed.Edge(16, 6, 2));

        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var scope = Scope(host, candidate);
        var pairs = scope
            .ConnectionsFrom(_ => true)
            .Where(pair => pair.Target.Key == 2 || pair.Target.Key == 4 || pair.Target.Key == 6);

        // Act
        var origins = await scope
            .Host(host.Nodes.AsNoTracking())
            .GraphWhereExists(
                pairs,
                (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var completePairs = await pairs.ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new long[]
            {
                1,
                2,
                3,
                5,
                6,
            },
            origins.Order());

        Assert.Equal(11, completePairs.Count);
        Assert.DoesNotContain(completePairs, pair => pair.Source.Key == pair.Target.Key);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_Existence_RejectsUnprovedDirectnessSpecializationAndKeepsTraversalConditions(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 3, 4));

        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var scope = Scope(host, candidate)
            .WhereTraversalEdges(edge => edge.Key != 13);

        var pairs = scope
            .ConnectionsFrom(node => node.Key <= 3)
            .Where(pair => pair.Target.Key == 4);

        var hostQuery = scope.Host(host.Nodes.AsNoTracking());

        // Act
        var origins = await hostQuery
            .GraphWhereExists(pairs, (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var direct = await hostQuery
            .GraphWhereExists(
                pairs,
                (row, pair) => row.Id == pair.Source.Key && pair.IsDirect)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var filtered = await hostQuery
            .GraphWhereExists(
                pairs.Where(pair => pair.Source.Key == 2),
                (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var observedTarget = await hostQuery
            .GraphWhereExists(
                pairs,
                (row, pair) => row.Id == pair.Target.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var reflexive = await hostQuery
            .GraphWhereExists(
                scope
                    .ConnectionsFrom(_ => true)
                    .IncludingSelfPairs()
                    .Where(pair => pair.Target.Key == 4),
                (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2 }, origins.Order());
        Assert.Equal(2L, Assert.Single(direct));
        Assert.Equal(2L, Assert.Single(filtered));
        Assert.Equal(4L, Assert.Single(observedTarget));
        Assert.Equal(new long[] { 1, 2, 4 }, reflexive.Order());
        Assert.Empty(host.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToPageAsync_ComposedScalarBasis_KeepsNativeNullableOrderSeekAndExactEmptyPageCount(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var scope = Scope(host, candidate);
        var query = scope
            .Nodes
            .Where(node => node.Key <= 5)
            .Join(
                host.Nodes.AsNoTracking(),
                node => node.Key,
                row => row.Id,
                (node, row) => new
                {
                    node.Key,
                    row.Name,
                })
            .Where(row => row.Key != 3)
            .OrderBy(row => row.Key == 2
                ? (long?)null
                : row.Key)
            .Select(row => row.Name);

        string[] expected = database.Target.IsPostgres
            ? ["node-1", "node-4", "node-5", "node-2"]
            : ["node-2", "node-1", "node-4", "node-5"];

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Seek(null, SeekDirection.Forward, 2, true),
            cancellationToken);

        var second = await query.ToPageAsync(
            new GraphPageRequest.Seek(
                query.ImportPosition(first.After!.Export()),
                SeekDirection.Forward,
                2,
                true),
            cancellationToken);

        var previous = await query.ToPageAsync(
            new GraphPageRequest.Seek(
                second.Before,
                SeekDirection.Backward,
                2),
            cancellationToken);

        var empty = await query.ToPageAsync(new GraphPageRequest.Offset(long.MaxValue, 0, true), cancellationToken);

        // Assert
        Assert.Equal(expected.Take(2), first.Items);
        Assert.Equal(expected.Skip(2), second.Items);
        Assert.Equal(first.Items, previous.Items);
        Assert.Equal(4L, first.TotalCount);
        Assert.Equal(4L, second.TotalCount);
        Assert.Empty(empty.Items);
        Assert.Equal(4L, empty.TotalCount);
        Assert.Null(empty.Before);
        Assert.Null(empty.After);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToPageAsync_ConstantScalarAndComplexOutputFallback_PreserveHiddenIdentity(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var scope = Scope(host, candidate);
        var constant = scope.Nodes.Select(_ => 42);
        var complex = scope.Nodes.Select(node => new
        {
            node.Key,
            Constant = 42,
        });

        var alternate = Scope(host, !candidate)
            .Nodes
            .Select(_ => 42);

        // Act
        var scalar = await constant.ToPageAsync(new GraphPageRequest.Offset(1, 3, true), cancellationToken);
        var fallback = await complex.ToPageAsync(new GraphPageRequest.Offset(1, 3, true), cancellationToken);
        var crossStrategy = await alternate.ToPageAsync(
            new GraphPageRequest.Seek(
                alternate.ImportPosition(scalar.After!.Export()),
                SeekDirection.Forward,
                1,
                true),
            cancellationToken);

        // Assert
        Assert.Equal(s_expectedProviderSetCandidate1, scalar.Items);
        Assert.Equal(new long[] { 2, 3, 4 }, fallback.Items.Select(row => row.Key));
        Assert.Equal(6L, scalar.TotalCount);
        Assert.Equal(6L, fallback.TotalCount);
        Assert.Equal(42, Assert.Single(crossStrategy.Items));
        Assert.Equal(6L, crossStrategy.TotalCount);
        Assert.NotEqual(
            scalar
                .PositionAt(0)
                .Export(),
            scalar
                .PositionAt(1)
                .Export());

        Assert.Empty(host.ChangeTracker.Entries());
    }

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
                    ResultBasisStrategy = candidate
                        ? GraphResultBasisStrategy.Shared
                        : GraphResultBasisStrategy.Direct,
                },
            });
}
