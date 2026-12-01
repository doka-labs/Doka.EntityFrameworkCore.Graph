namespace Doka.Graph.Tests;

public sealed partial class GraphWeightedCandidateTests
{
    [Theory]
    [MemberData(nameof(FailureStrategies))]
    public async Task ForCompactLong_CandidateReadFailure_KeepsOriginalAndIndependentCleanupFailures(
        int candidate
    )
    {
        // Arrange
        var original = new InvalidOperationException("weighted-read-sentinel");
        var cleanup = new InvalidOperationException("weighted-cleanup-sentinel");
        var source = new GraphCostReadSourceFixture<int, long>([0, 1], [new CostTestEdge<int, long>(1, 0, 1, 1)])
        {
            ReadFailure = original,
            DisposeFailure = cleanup,
        };

        var strategy = (GraphCostSearchStrategy)candidate;
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 10000 };
        var signed = candidate is not (8 or 12 or 16 or 20 or 24 or 28);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if ((strategy & GraphCostSearchStrategy.CompactArithmetic) != 0)
            {
                var traversal = GraphCostTraversal.ForCompactLong(source, strategy: strategy);

                if (signed)
                {
                    await traversal.MinimumSignedCostAsync(
                        0,
                        1,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: TestContext.Current.CancellationToken);
                }
                else
                {
                    await traversal.MinimumCostAsync(
                        0,
                        1,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: TestContext.Current.CancellationToken);
                }
            }
            else
            {
                var traversal = GraphCostTraversal.ForLong(source, strategy: strategy);

                if (signed)
                {
                    await traversal.MinimumSignedCostAsync(
                        0,
                        1,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: TestContext.Current.CancellationToken);
                }
                else
                {
                    await traversal.MinimumCostAsync(
                        0,
                        1,
                        options: options,
                        direction: GraphTraversalDirection.Forward,
                        cancellationToken: TestContext.Current.CancellationToken);
                }
            }
        });

        // Assert
        var aggregate = Assert
            .IsType<AggregateException>(failure)
            .Flatten();

        Assert.Contains(original, aggregate.InnerExceptions);
        Assert.Contains(cleanup, aggregate.InnerExceptions);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }
}
