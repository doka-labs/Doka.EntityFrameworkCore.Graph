namespace Doka.Graph.Tests;

/// <summary>Exercises the virtual first departure and a real return under the same source-node transfer rule.</summary>
public sealed class GraphJourneySourceTransferTests
{
    [Theory]
    [InlineData(1, "A", true, (int)GraphJourneyReduction.None)]
    [InlineData(1, "A", true, (int)GraphJourneyReduction.All)]
    [InlineData(1, "T", false, (int)GraphJourneyReduction.None)]
    [InlineData(1, "T", false, (int)GraphJourneyReduction.All)]
    [InlineData(0, "T", true, (int)GraphJourneyReduction.None)]
    [InlineData(0, "T", true, (int)GraphJourneyReduction.All)]
    public async Task ExecuteAsync_Source_TransferIsIgnoredOnlyBeforeTheFirstRealEdge(
        long sourceMinimum,
        string target,
        bool expected,
        int reductionValue
    )
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("S", MinimumTransferTicks: sourceMinimum), new JourneyOracleNode("A"),
                new JourneyOracleNode("T"),
            ],
            [Edge(11, "S", "A", 0, 1, 0), Edge(12, "A", "S", 0, 1, 1), Edge(13, "S", "T", 1, 2, 0)]);

        var source = GraphJourneyOracle.CreateSource(graph);
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival);

        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 1000,
            MaxRetainedSearchStates = 1000,
        };

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(
                source,
                reductions: (GraphJourneyReduction)reductionValue).ExecuteAsync(
                "S",
                target,
                request,
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(expected, result.Exists);

        if (!expected)
        {
            Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
            Assert.Null(result.Journey);

            return;
        }

        var journey = Assert.IsType<GraphJourney<string, string, int>>(result.Journey);
        Assert.True(result.IsOptimal);
        Assert.Equal(0, journey.FirstDepartureUtc!.Value.Ticks);
        Assert.Equal(0, journey.InitialDelay.Ticks);
        Assert.Equal(0, journey.TotalWaiting.Ticks);
        Assert.Equal(
            target == "A"
                ? 0
                : 1,
            journey.ArrivalUtc.Ticks);

        Assert.Equal(
            target == "A"
                ? 1
                : 3,
            journey.Count);

        Assert.Equal(11, journey[0].Edge.Key);
        Assert.Equal("S", journey[0].From.Key);
        Assert.Equal("A", journey[0].To.Key);

        if (target == "T")
        {
            // WHY: The final departure follows a real return at tick1; it cannot reuse the virtual initial exemption.
            Assert.Equal(12, journey[1].Edge.Key);
            Assert.Equal(13, journey[2].Edge.Key);
            Assert.Equal(1, journey[1].ArrivalUtc.Ticks);
            Assert.Equal(1, journey[2].VisitArrivalUtc.Ticks);
            Assert.Equal(1, journey[2].DepartureUtc.Ticks);
        }

        GraphJourneyWitnessOracle.AssertValid(graph, "S", target, request, journey);
    }

    private static JourneyOracleEdge Edge(
        int key,
        string from,
        string to,
        long start,
        long end,
        long duration
    ) => new(
        key,
        from,
        to,
        [new JourneyOracleWindow(start, end)],
        [new JourneyOracleSection(new JourneyOracleWindow(start, end), duration, 0, 1)]);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
