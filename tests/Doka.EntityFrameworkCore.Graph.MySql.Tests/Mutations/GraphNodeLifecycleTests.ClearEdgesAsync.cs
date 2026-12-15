namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>Preserves nodes and the usable owner on clear, then explicitly ends the graph-owned owner.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ClearEdgesAsync_Clear_PreservesNodesAndInstanceWhileEndRetiresTheActualOwner(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var writer = graph.Mutations();

        // Act
        var cleared = await writer.Instance.ClearEdgesAsync(cancellationToken);
        var nodesAfterClear = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var ownersAfterClear = await host
            .Set<NativeGraphInstance>()
            .CountAsync(cancellationToken);

        var ended = await writer.Instance.EndAsync(cancellationToken);
        var next = await Record.ExceptionAsync(() => writer
            .Node(2L)
            .EnsureAsync(cancellationToken));

        var ownerCount = await host
            .Set<NativeGraphInstance>()
            .CountAsync(cancellationToken);

        var nodeCount = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edgeCount = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(3L, cleared.Removed);
        Assert.Equal(3, nodesAfterClear);
        Assert.Equal(1, ownersAfterClear);
        Assert.Equal(7L, ended.Graph.Key);
        Assert.IsType<GraphException>(next, exactMatch: false);
        Assert.Equal(0, ownerCount);
        Assert.Equal(0, nodeCount);
        Assert.Equal(0, edgeCount);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
