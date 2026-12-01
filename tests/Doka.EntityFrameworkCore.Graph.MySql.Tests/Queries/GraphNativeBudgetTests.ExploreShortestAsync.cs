namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeBudgetTests
{
    [Theory]
    [MemberData(nameof(PathProofCases))]
    public async Task ExploreShortestAsync_PublicPathExploration_DistinguishesFoundNoRouteAndUnknownForBothTerminals(
        string target,
        bool shortest,
        string outcome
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

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = outcome == "unknown"
                        ? 1
                        : 1000,
                    MaxRetainedSearchStates = 10000,
                })
            .PathsBetween(
                1,
                outcome == "no-route"
                    ? 6
                    : 4);

        using var observation = database.Probe.Observe();

        // Act
        var result = shortest
            ? await query.ExploreShortestAsync(cancellationToken)
            : await query.ExploreFindAsync(cancellationToken);

        // Assert
        if (outcome == "unknown")
        {
            Assert.False(result.IsComplete);
            Assert.Null(result.Result);
            Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        }
        else
        {
            Assert.True(result.IsComplete);
            Assert.Equal(GraphStopReason.Completed, result.StopReason);
            var proof = Assert.IsType<GraphPathResult<long, long, SimpleEdgeKey<long>>>(result.Result);
            Assert.Equal(
                outcome == "found"
                    ? GraphPathOutcome.Found
                    : GraphPathOutcome.NoRoute,
                proof.Outcome);

            if (outcome == "found")
            {
                var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(proof.Path);
                GraphDirectReadTests.AssertLiteralWitness(path, 1, 4);

                if (shortest)
                {
                    Assert.Equal(2, path.Count);
                }
            }
            else
            {
                Assert.Null(proof.Path);
            }
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
