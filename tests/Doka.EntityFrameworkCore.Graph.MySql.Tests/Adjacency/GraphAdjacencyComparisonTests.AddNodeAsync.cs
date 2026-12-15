namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyComparisonTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks removal/reintroduction and independent multiedge identities in every physical layout.</summary>
    [Theory]
    [MemberData(nameof(LockCases))]
    public async Task AddNodeAsync_WideIdentityLifecycle_KeepsParallelOriginalsAndRollsBackAllDerivedChanges(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureWide(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await SeedWideAsync(context, 2, cancellationToken);

        if (layout is not "direct")
        {
            await using var initialize = await context.Database.BeginTransactionAsync(cancellationToken);
            await context
                .Graph<WidePhysicalGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);

            await initialize.CommitAsync(cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<WidePhysicalGraph>()
            .InGraph(7L);

        var writer = graph.Mutations();
        var isolated = WideNodeKey(3);
        var parallelKey = WideOriginalKey(2);

        // Act
        var nodeAdded = await writer.AddNodeAsync(isolated, cancellationToken);
        var nodeRemoved = await writer
            .Node(isolated)
            .RemoveAsync(cancellationToken);

        var nodeReintroduced = await writer.AddNodeAsync(isolated, cancellationToken);
        var parallel = await writer.AddNamedEdgeAsync(
            parallelKey,
            new EdgeInput<NativeCode>(WideNodeKey(1), WideNodeKey(2)),
            cancellationToken);

        var removed = await writer
            .Edge(WideOriginalKey(1))
            .RemoveAsync(cancellationToken);

        var path = await graph
            .PathsBetween(WideNodeKey(1), WideNodeKey(2))
            .ShortestAsync(cancellationToken);

        var participates = await graph.ContainsNodeAsync(isolated, cancellationToken);
        await transaction.RollbackAsync(cancellationToken);

        await using var after = database.CreateContext();
        await after.Database.OpenConnectionAsync(cancellationToken);
        await using var read = await after.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var afterGraph = after
            .Graph<WidePhysicalGraph>()
            .InGraph(7L);

        var restored = await afterGraph
            .PathsBetween(WideNodeKey(1), WideNodeKey(2))
            .ShortestAsync(cancellationToken);

        var rolledBackNode = await afterGraph.ContainsNodeAsync(isolated, cancellationToken);
        var originals = await after
            .Set<WidePhysicalOriginal>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, nodeAdded.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, nodeRemoved.Outcome);
        Assert.Equal(GraphAddOutcome.Added, nodeReintroduced.Outcome);
        Assert.Equal(GraphAddOutcome.Added, parallel.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(
            parallelKey,
            Assert.Single(Assert.IsType<GraphPath<long, NativeCode, NativeCode>>(path.Path))
                .Edge.Key);

        Assert.True(participates);
        Assert.False(rolledBackNode);
        Assert.Equal(
            WideOriginalKey(1),
            Assert.Single(originals)
                .Id);

        Assert.Equal(
            WideOriginalKey(1),
            Assert.Single(Assert.IsType<GraphPath<long, NativeCode, NativeCode>>(restored.Path))
                .Edge.Key);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
