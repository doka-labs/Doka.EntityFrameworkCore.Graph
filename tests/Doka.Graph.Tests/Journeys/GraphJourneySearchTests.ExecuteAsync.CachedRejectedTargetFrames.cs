namespace Doka.Graph.Tests;

public sealed partial class GraphJourneySearchTests
{
    [Theory]
    [InlineData(GraphJourneyObjective.Any)]
    [InlineData(GraphJourneyObjective.Existence)]
    public async Task ExecuteAsync_CachedRejectedTargetFrames_YieldToAnOrdinarySiblingWithoutDrainingTheirList(
        GraphJourneyObjective objective
    )
    {
        // Arrange
        var target = new JourneyRejectedTargetSource();
        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("V", target), Node("T"),
            ],
            [
                new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromTicks(1)),
                new JourneyTestEdge<string>(12, "S", "T", TimeSpan.Zero),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            objective);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = 3,
                MaxRetainedSearchStates = 1024,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.Exists);
        Assert.Equal(1, target.ReadCalls);
        Assert.InRange(source.LastExecution!.ExaminedTransitions!.Value, 2, 3);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(2, source.JourneyInspectCalls);

        if (objective is GraphJourneyObjective.Any)
        {
            Assert.NotNull(result.Journey);
            var journeyStep = Assert.Single(result.Journey);
            Assert.Equal(12, journeyStep.Edge.Key);
        }
        else
        {
            Assert.Null(result.Journey);
        }
    }
}
