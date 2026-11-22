namespace Doka.Graph.Consumer.Tests;

/// <summary>Qualifies the executable index sample as an independent public API consumer on native servers.</summary>
public sealed partial class NodeIndexConsumerTests
{
    private static readonly double[] s_origin = [0, 0];
    private static readonly double[] s_upper = [1, 1];
    private static readonly long[] s_initialPriority = [3, 1, 2];
    private static readonly long[] s_changedPriority = [3, 1];
    private static readonly long[] s_initialBox = [1, 3];
    private static readonly long[] s_originPoint = [1];
    private static readonly long[] s_movedPoint = [3];
    private readonly ConsumerDatabaseFixture _fixture;

    /// <summary>Uses the existing assembly-owned server and per-case database isolation.</summary>
    /// <param name="fixture">The shared native server fixture.</param>
    public NodeIndexConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets all explicitly selected native MySQL/MariaDB profiles.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var cases = new TheoryData<string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Indexed IReadOnlyList access avoids its interface enumerator while preserving target order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias);
            }

            return cases;
        }
    }

    /// <summary>Preserves captured readers while live indexes follow Host changes and savepoint rollback.</summary>
    /// <param name="target">The selected joint native profile.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task KdKeysAsync_SampleIndexes_KeepFixedReadersAndRestoreLiveViewsAfterRollback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = database.CreateContext<IndexCatalogContext>(options => new IndexCatalogContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await IndexCatalogSeed.AddAsync(host, cancellationToken);
        var graph = host
            .Graph<PointCatalogGraph>()
            .InGraph(7L);

        using var fixedSpatial = await graph
            .KdIndex("nearby-fixed")
            .RefreshAsync(cancellationToken);

        using var liveSpatial = await graph
            .KdIndex("nearby-live")
            .RefreshAsync(cancellationToken);

        using var fixedPriority = await graph
            .OrderedIndex<long?>("priority-fixed")
            .RefreshAsync(cancellationToken);

        using var livePriority = await graph
            .OrderedIndex<long?>("priority-live")
            .RefreshAsync(cancellationToken);

        await transaction.CreateSavepointAsync("before_change", cancellationToken);

        // Act
        var beforeNearest = await KdKeysAsync(fixedSpatial.Nearest(s_origin, 1), cancellationToken);
        var beforeBox = await KdKeysAsync(liveSpatial.WithinRange(s_origin, s_upper), cancellationToken);
        var beforePriority = await PriorityKeysAsync(fixedPriority, cancellationToken);
        var moved = await host.Points.SingleAsync(row => row.CatalogId == 7 && row.Id == 1, cancellationToken);
        moved.X = 9;
        moved.Y = 9;
        moved.Priority = 5;
        var excluded = await host.Points.SingleAsync(row => row.CatalogId == 7 && row.Id == 2, cancellationToken);
        excluded.Active = false;
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        using var changedSpatial = await graph
            .KdIndex("nearby-live")
            .OpenAsync(cancellationToken);

        using var changedPriority = await graph
            .OrderedIndex<long?>("priority-live")
            .OpenAsync(cancellationToken);

        var changedNearest = await KdKeysAsync(changedSpatial.Nearest(s_origin, 1), cancellationToken);
        var changedOrder = await PriorityKeysAsync(changedPriority, cancellationToken);
        var fixedNearest = await KdKeysAsync(fixedSpatial.Nearest(s_origin, 1), cancellationToken);
        var fixedOrder = await PriorityKeysAsync(fixedPriority, cancellationToken);
        var pointCount = await host.Points.CountAsync(cancellationToken);
        await transaction.RollbackToSavepointAsync("before_change", cancellationToken);
        host.ChangeTracker.Clear();
        using var restoredSpatial = await graph
            .KdIndex("nearby-live")
            .OpenAsync(cancellationToken);

        using var restoredPriority = await graph
            .OrderedIndex<long?>("priority-live")
            .OpenAsync(cancellationToken);

        var restoredNearest = await KdKeysAsync(restoredSpatial.Nearest(s_origin, 1), cancellationToken);
        var restoredOrder = await PriorityKeysAsync(restoredPriority, cancellationToken);

        // Assert
        Assert.Equal(s_originPoint, beforeNearest);
        Assert.Equal(s_initialBox, beforeBox);
        Assert.Equal(s_initialPriority, beforePriority);
        Assert.Equal(s_movedPoint, changedNearest);
        Assert.Equal(s_changedPriority, changedOrder);
        Assert.Equal(s_originPoint, fixedNearest);
        Assert.Equal(s_initialPriority, fixedOrder);
        Assert.Equal(3, pointCount);
        Assert.Equal(s_originPoint, restoredNearest);
        Assert.Equal(s_initialPriority, restoredOrder);
        Assert.NotEqual(liveSpatial.Generation, changedSpatial.Generation);
        Assert.Equal(liveSpatial.Generation, restoredSpatial.Generation);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static async Task<long[]> KdKeysAsync(
        GraphNodeIndexQuery<GraphKdMatch<long, long>> query,
        CancellationToken cancellationToken
    )
    {
        var keys = new List<long>();

        // WHY: Query execution already captures the token; consumer demand deliberately preserves that same token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var match in query
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            keys.Add(match.Node.Key);
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return keys.ToArray();
    }

    private static async Task<long[]> PriorityKeysAsync(
        GraphOrderedIndexSnapshot<long, long, long?> snapshot,
        CancellationToken cancellationToken
    )
    {
        var keys = new List<long>();

        // WHY: Query execution already captures the token; consumer demand deliberately preserves that same token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var entry in snapshot
            .Enumerate(false)
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            keys.Add(entry.Reference.Key);
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return keys.ToArray();
    }
}
