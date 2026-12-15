namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderCyclicSelfPairTests
{
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ComposeGraph_BudgetExceeded_RejectsPartialResultsAndKeepsHostUsable(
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

        var pairs = Scope(host, candidate)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1 })
            .ConnectionsTo(_ => true)
            .IncludingCyclicSelfPairs()
            .Select(pair => pair.Source.Key);

        // Act
        var failure = await Record.ExceptionAsync(() => host
            .Nodes
            .ComposeGraph(pairs, (rows, paths) => rows.Where(node => paths.Contains(node.Id)))
            .ToListAsync(cancellationToken));

        var nodesAfterFailure = await host.Nodes.CountAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(6, nodesAfterFailure);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ComposeGraph_UnownedOrEscapingRoots_RejectsBeforeExecution(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        var pairs = Scope(host, candidate)
            .ConnectionsTo(_ => true)
            .Select(pair => pair.Source.Key);

        // Act
        // WHY: Record invokes the query factory synchronously before either context leaves scope.
        // ReSharper disable once AccessToDisposedClosure
        var escape = Record.Exception(() => host.Nodes.ComposeGraph(
            pairs,
            (rows, paths) => rows.Select(node => new
            {
                node.Id,
                Paths = paths,
            })));

        // WHY: Record invokes the query factory synchronously before either context leaves scope.
        // ReSharper disable once AccessToDisposedClosure
        var bypass = Record.Exception(() => host.Nodes.ComposeGraph(
            pairs,
            (rows, paths) => rows
                .IgnoreQueryFilters()
                .Where(node => paths.Contains(node.Id))));

        // WHY: Record invokes the query factory synchronously before either context leaves scope.
        // ReSharper disable once AccessToDisposedClosure
        var captured = Record.Exception(() => host.Nodes.ComposeGraph(
            pairs,

            // WHY: Composition inspects and rejects the captured root before the context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            (rows, paths) => rows.Where(node => paths.Contains(node.Id) && host.Nodes.Any())));

        // WHY: Record invokes the query factory synchronously before either context leaves scope.
        // ReSharper disable once AccessToDisposedClosure
        var tracking = Record.Exception(() => host
            .Nodes
            .AsTracking()
            .ComposeGraph(pairs, (rows, paths) => rows.Where(node => paths.Contains(node.Id))));

        // WHY: Record invokes the query factory synchronously before either context leaves scope.
        // ReSharper disable once AccessToDisposedClosure
        var missing = Record.Exception(() => host.Nodes.ComposeGraph(pairs, (rows, paths) => rows));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(escape)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(bypass)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(captured)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(tracking)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(missing)
                .Reason);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ComposeGraph_PositivePaths_ComposesJoinsExistenceCountsAndPaging(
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

        var pairs = Scope(host, candidate)
            .ConnectionsTo(_ => true)
            .IncludingCyclicSelfPairs()
            .Select(pair => new
            {
                Source = pair.Source.Key,
                Target = pair.Target.Key,
                pair.IsDirect,
            });

        var nodes = host.Nodes.AsNoTracking();
        var joined = nodes.ComposeGraph(
            pairs,
            (rows, paths) => from node in rows
                join path in paths on node.Id equals path.Source
                select new
                {
                    node.Id,
                    path.Target,
                    path.IsDirect,
                });

        // Act
        var count = await joined.LongCountAsync(cancellationToken);
        var page = await nodes
            .ComposeGraph(
                pairs,
                (rows, paths) => rows
                    .Where(node => paths.Any(path => node.Id == path.Source && path.Target == path.Source))
                    .OrderByDescending(node => node.Id)
                    .Skip(1)
                    .Take(2)
                    .Select(node => node.Id))
            .ToListAsync(cancellationToken);

        var direct = await joined
            .Where(pair => pair.Id == pair.Target && pair.IsDirect)
            .Select(pair => pair.Id)
            .ToListAsync(cancellationToken);

        var intermediates = await nodes
            .ComposeGraph(
                pairs,
                (rows, paths) => rows
                    .Where(node => paths.Any(path => path.Source == node.Id)
                        && paths.Any(path => path.Target == node.Id))
                    .OrderBy(node => node.Id)
                    .Select(node => node.Id))
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(10, count);
        Assert.Equal([4L, 3L], page);
        Assert.Equal([4L], direct);
        Assert.Equal([2L, 3L, 4L, 5L], intermediates);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ComposeGraph_FilteredDiamond_DeduplicatesPathsAndKeepsHostRowsUntracked(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 1, 3),
            ProviderSeed.Edge(13, 2, 4),
            ProviderSeed.Edge(14, 3, 4),
            ProviderSeed.Edge(15, 1, 4),
            ProviderSeed.Edge(16, 1, 5));

        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var pairs = Scope(host, candidate)
            .WhereTraversalEdges(edge => edge.Key != 15 && edge.Key != 16)
            .ConnectionsFrom(node => node.Key == 1)
            .IncludingCyclicSelfPairs()
            .Select(pair => new
            {
                Target = pair.Target.Key,
                pair.IsDirect,
            });

        // Act
        var result = await host
            .Nodes
            .ComposeGraph(
                pairs,
                (rows, paths) => from node in rows
                    join path in paths on node.Id equals path.Target
                    where !path.IsDirect
                    select node)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            4L,
            Assert.Single(result)
                .Id);

        Assert.Empty(host.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ComposeGraph_AnotherHost_RejectsBeforeExecution(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var other = database.CreateContext();
        var pairs = Scope(host, candidate)
            .ConnectionsFrom(_ => true);

        // Act
        // WHY: Record invokes the query factory synchronously before either context leaves scope.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => other.Nodes.ComposeGraph(
            pairs,
            (rows, paths) => rows.Where(_ => paths.Any())));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }
}
