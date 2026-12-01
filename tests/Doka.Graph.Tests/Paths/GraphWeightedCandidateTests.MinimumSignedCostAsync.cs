namespace Doka.Graph.Tests;

public sealed partial class GraphWeightedCandidateTests
{
    [Theory]
    [MemberData(nameof(SignedStrategies))]
    public async Task MinimumSignedCostAsync_MixedScaleCompensatedPrefix_WidensWithoutChangingTheExactWinner(
        int candidate
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, decimal>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, decimal>(1, 0, 1, decimal.MaxValue),
                new CostTestEdge<int, decimal>(2, 1, 2, 0.0000000000000000000000000001m),
                new CostTestEdge<int, decimal>(3, 2, 3, -decimal.MaxValue),
                new CostTestEdge<int, decimal>(4, 0, 3, 1m),
            ]);

        var strategy = (GraphCostSearchStrategy)candidate;
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 10000 };

        // Act
        var result = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0
            ? await GraphCostTraversal
                .ForCompactDecimal(source, strategy: strategy)
                .MinimumSignedCostAsync(
                    0,
                    3,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken)
            : await GraphCostTraversal
                .ForDecimal(source, strategy: strategy)
                .MinimumSignedCostAsync(
                    0,
                    3,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.Found, result.Outcome);
        Assert.Equal(0.0000000000000000000000000001m, result.Path!.Cost);
        Assert.Equal(s_expectedEdgeKeysOneToThree, result.Path.Path.Select(step => step.Edge.Key));
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [MemberData(nameof(SignedStrategies))]
    public async Task MinimumSignedCostAsync_IrrelevantMissingNegativeCycle_DoesNotValidateOrDestroyAFiniteRoute(
        int candidate
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2, 3],
            [
                new CostTestEdge<int, long>(1, 0, 1, 5),
                new CostTestEdge<int, long>(2, 0, 2, 0, HasCost: false),
                new CostTestEdge<int, long>(3, 2, 3, -2),
                new CostTestEdge<int, long>(4, 3, 2, 1),
            ]);

        var strategy = (GraphCostSearchStrategy)candidate;

        // Act
        var result = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0
            ? await GraphCostTraversal
                .ForCompactLong(source, strategy: strategy)
                .MinimumSignedCostAsync(
                    0,
                    1,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken)
            : await GraphCostTraversal
                .ForLong(source, strategy: strategy)
                .MinimumSignedCostAsync(
                    0,
                    1,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphSignedCostOutcome.Found, result.Outcome);
        Assert.Equal(5L, result.Path!.Cost);
        Assert.Equal(
            1,
            Assert.Single(result.Path.Path)
                .Edge.Key);

        Assert.Equal(0, source.LiveCursors);
    }

    [Theory]
    [MemberData(nameof(SignedStrategies))]
    public async Task MinimumSignedCostAsync_WorkOrRetention_StopRetiresEveryCandidateOwner(
        int candidate
    )
    {
        // Arrange
        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1, 2],
            [
                new CostTestEdge<int, long>(1, 0, 1, 1),
                new CostTestEdge<int, long>(2, 1, 2, 1),
            ]);

        var strategy = (GraphCostSearchStrategy)candidate;
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 5 };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if ((strategy & GraphCostSearchStrategy.CompactArithmetic) != 0)
            {
                await GraphCostTraversal
                    .ForCompactLong(source, strategy: strategy)
                    .MinimumSignedCostAsync(
                        0,
                        2,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await GraphCostTraversal
                    .ForLong(source, strategy: strategy)
                    .MinimumSignedCostAsync(
                        0,
                        2,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }
}
