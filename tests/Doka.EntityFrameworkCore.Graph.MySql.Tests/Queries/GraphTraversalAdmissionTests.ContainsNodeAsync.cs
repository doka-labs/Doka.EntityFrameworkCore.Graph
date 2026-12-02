namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTraversalAdmissionTests
{
    [Theory]
    [MemberData(nameof(RejectedStartCases))]
    public async Task ContainsNodeAsync_PopulationExistenceAndRejectedStart_HaveExplicitTerminalOutcomes(
        string target,
        string operation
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

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WhereTraversalNodes(node => node.Key != 1);

        using var observation = database.Probe.Observe();
        bool? answer = null;
        GraphPathResult<long, long, SimpleEdgeKey<long>>? path = null;

        // Act
        switch (operation)
        {
            case "contains":
                answer = await scope.ContainsNodeAsync(1, cancellationToken);
                break;
            case "reachability":
                answer = await scope.CanReachAsync(1, 4, cancellationToken);
                break;
            case "shortest":
                path = await scope
                    .PathsBetween(1, 4)
                    .ShortestAsync(cancellationToken);

                break;
        }

        // Assert
        if (operation == "shortest")
        {
            var result = Assert.IsType<GraphPathResult<long, long, SimpleEdgeKey<long>>>(path);
            Assert.Equal(GraphPathOutcome.NoRoute, result.Outcome);
            Assert.Null(result.Path);
        }
        else
        {
            Assert.Equal(operation == "contains", answer);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
