namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContinuationTests
{
    /// <summary>Keeps budget ownership and cleanup when the continuation scan exhausts transition credit.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreAsync_ContinuationBudget_StopIsOwnedAndReleasesAllProbeResources(
        bool targetBound
    )
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(1, "S", "V", TimeSpan.Zero),
            new JourneyTestEdge<string>(2, "V", "T", TimeSpan.Zero, Availability: Windows(4, 5)),
        ]);

        // Act
        var result = await Engine(
                source,
                targetBound
                    ? GraphJourneyReduction.R6
                    : GraphJourneyReduction.R5)
            .ExploreAsync(
                "S",
                "T",
                Request(GraphJourneyObjective.EarliestArrival, 5, 10),
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1,
                    MaxRetainedSearchStates = long.MaxValue,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        Assert.Null(result.Result);
        Closed(source);
    }
}
