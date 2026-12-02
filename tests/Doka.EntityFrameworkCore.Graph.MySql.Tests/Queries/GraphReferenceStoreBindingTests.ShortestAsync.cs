namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceStoreBindingTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ShortestAsync_NativePathOutputs_PreserveTheCompleteDomainAfterContextDisposal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 1,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 2,
                });

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        var context = database.CreateContext();
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var captured = scope.Reference;
        await using var consumer = database.CreateContext();
        var consumerScope = consumer
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var result = await scope
            .PathsBetween(1, 2)
            .ShortestAsync(cancellationToken);

        // WHY: Close the transaction before disposing its context and proving that returned typed references remain
        // usable independently.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await context.DisposeAsync();
        var key = consumerScope.NodeKey(result.Path!.End);

        // Assert
        var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        Assert.Equal(2, key);
        Assert.Equal(captured, path.Start.Graph);
        Assert.Equal(captured, path.End.Graph);
        var step = Assert.Single(path);
        Assert.Equal(captured, step.Edge.Graph);
        Assert.Same(captured.Domain, step.From.Graph.Domain);
        Assert.Same(captured.Domain, step.To.Graph.Domain);
        Assert.Equal(captured, consumerScope.Reference);
    }
}
