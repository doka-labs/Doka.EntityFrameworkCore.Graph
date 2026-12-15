namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>A constant fixed-instance key grants no permission to manufacture an ended lifetime.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EndAsync_FixedInstanceWithoutLifetimeOwner_RejectsEndBeforeEffects(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, false, false);
                model.HasGraph<FixedGraph>(graph =>
                {
                    graph
                        .HasIdentity("lifecycle.fixed")
                        .IsDirected()
                        .FixedInstance(7L);

                    graph.Nodes<NativeNode>(node => node.HasNodeKey(row => row.Id));
                    graph.Edges<NativeEdge>(edge => edge
                        .HasSource(row => row.FromId)
                        .HasTarget(row => row.ToId));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host
            .Graph<FixedGraph>()
            .InGraph(7L)
            .Mutations()
            .Instance
            .EndAsync(cancellationToken));

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var nodeCount = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var instanceCount = await host
            .Set<NativeGraphInstance>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(3, edges);
        Assert.Equal(3, nodeCount);
        Assert.Equal(1, instanceCount);
    }
}
