using Doka.Graph.Indexes.Consumer;

namespace Doka.Graph.Consumer.Tests;

public sealed partial class NodeIndexConsumerTests
{
    /// <summary>Reopens persisted generations and keeps fixed process activation local to its Host rental.</summary>
    /// <param name="target">The selected joint native profile.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task DatabaseGenerationsReopenAcrossContextsWithoutSharingProcessPayloads(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        Guid spatialGeneration;
        Guid priorityGeneration;
        Guid processGeneration;

        await using (var initial =
            database.CreateContext<IndexCatalogContext>(options => new IndexCatalogContext(options)))
        {
            await initial.Database.EnsureCreatedAsync(cancellationToken);
            await using var transaction = await initial.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            await IndexCatalogSeed.AddAsync(initial, cancellationToken);
            var graph = initial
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

            spatialGeneration = liveSpatial.Generation;
            priorityGeneration = fixedPriority.Generation;
            processGeneration = livePriority.Generation;
            await transaction.CommitAsync(cancellationToken);
        }

        await using var reopened =
            database.CreateContext<IndexCatalogContext>(options => new IndexCatalogContext(options));

        await using var read = await reopened.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var selected = reopened
            .Graph<PointCatalogGraph>()
            .InGraph(7L);

        // Act
        using var spatial = await selected
            .KdIndex("nearby-live")
            .OpenAsync(cancellationToken);

        using var priority = await selected
            .OrderedIndex<long?>("priority-fixed")
            .OpenAsync(cancellationToken);

        using var current = await selected
            .OrderedIndex<long?>("priority-live")
            .OpenAsync(cancellationToken);

        var nearby = await KdKeysAsync(spatial.Nearest(s_origin, 1), cancellationToken);
        var persistedOrder = await PriorityKeysAsync(priority, cancellationToken);
        var scopedOrder = await PriorityKeysAsync(current, cancellationToken);
        var missingProcess = await Record.ExceptionAsync(() => selected
            .KdIndex("nearby-fixed")
            .OpenAsync(cancellationToken));

        // Assert
        Assert.Equal(spatialGeneration, spatial.Generation);
        Assert.Equal(priorityGeneration, priority.Generation);
        Assert.NotEqual(processGeneration, current.Generation);
        Assert.Equal(s_originPoint, nearby);
        Assert.Equal(s_initialPriority, persistedOrder);
        Assert.Equal(s_initialPriority, scopedOrder);
        Assert.Equal(GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(missingProcess)
                .Reason);

        Assert.Empty(reopened.ChangeTracker.Entries());
        Assert.Same(read, reopened.Database.CurrentTransaction);
    }
}
