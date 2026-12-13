namespace Doka.Graph.Tests;

/// <summary>Checks the latest-start proof against earlier departures without depending on clock speed.</summary>
public sealed class GraphJourneyDelayTests
{
    private static readonly DateTime s_ready = new(
        2030,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    [Fact]
    public async Task ExecuteAsync_FastestWithOpenSuffix_ExaminesOneDeparturePerHop()
    {
        // Arrange
        var diagnostics = Observe();
        var source = Create(80, null);
        var request = Request(80, 320);

        // Act
        var result = await ExecuteAsync(source, request, diagnostics);

        // Assert
        var journey = Assert.IsType<GraphJourney<string, int, int>>(result.Journey);
        Assert.Equal(8, journey.Count);
        Assert.Equal(TimeSpan.FromTicks(80), journey.Duration);
        Assert.Equal(TimeSpan.Zero, journey.TotalWaiting);
        Assert.InRange(diagnostics.Expanded, 8, 9);
        Assert.Equal(0, diagnostics.Snapshot!.ObservedRetained);
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    [Fact]
    public async Task ExecuteAsync_EarlierTransferClosesBeforeLatestStart_FindsFasterEarlierRoute()
    {
        // Arrange
        var source = Create(8, 14);
        var diagnostics = Observe();
        var request = Request(8, 320);

        // Act
        var result = await ExecuteAsync(source, request, diagnostics);

        // Assert
        var journey = Assert.IsType<GraphJourney<string, int, int>>(result.Journey);
        Assert.Equal(8, journey.Count);
        Assert.Equal(s_ready.AddTicks(3), journey.FirstDepartureUtc);
        Assert.Equal(TimeSpan.FromTicks(85), journey.Duration);
        Assert.Equal(0, diagnostics.Snapshot!.ObservedRetained);
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    [Fact]
    public async Task ExecuteAsync_LatestStartMissesDeadline_FindsFeasibleEarlierRoute()
    {
        // Arrange
        var source = Create(4, null);
        var diagnostics = Observe();
        var request = Request(8, 86);

        // Act
        var result = await ExecuteAsync(source, request, diagnostics);

        // Assert
        var journey = Assert.IsType<GraphJourney<string, int, int>>(result.Journey);
        Assert.Equal(8, journey.Count);
        Assert.Equal(TimeSpan.FromTicks(80), journey.Duration);
        Assert.True(journey.ArrivalUtc <= s_ready.AddTicks(86));
        Assert.Equal(0, diagnostics.Snapshot!.ObservedRetained);
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    [Theory]
    [InlineData(2, 1, 0)]
    [InlineData(3, 2, 4)]
    public async Task ExecuteAsync_ClosingAlternative_PreservesDurationThenHopOrder(
        int directTicks,
        int expectedHops,
        int expectedStart
    )
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<int>(
            [
                GraphJourneyReadSourceFixture<int>.Node(0),
                GraphJourneyReadSourceFixture<int>.Node(1),
                GraphJourneyReadSourceFixture<int>.Node(8),
            ],
            [
                new JourneyTestEdge<int>(1, 0, 1, TimeSpan.FromTicks(1)),
                new JourneyTestEdge<int>(
                    2,
                    1,
                    8,
                    TimeSpan.FromTicks(1),
                    Availability: Window(5, null)),
                new JourneyTestEdge<int>(3, 0, 8, TimeSpan.FromTicks(directTicks), Availability: Window(0, 1)),
            ]);

        var request = Request(4, 6);
        var diagnostics = Observe();

        // Act
        var result = await ExecuteAsync(source, request, diagnostics);

        // Assert
        var journey = Assert.IsType<GraphJourney<string, int, int>>(result.Journey);
        Assert.Equal(expectedHops, journey.Count);
        Assert.Equal(s_ready.AddTicks(expectedStart), journey.FirstDepartureUtc);
        Assert.Equal(TimeSpan.FromTicks(2), journey.Duration);
        Assert.Equal(0, diagnostics.Snapshot!.ObservedRetained);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    private static GraphWindowSetAvailabilitySource Window(
        int start,
        int? end
    ) => new(
        GraphWindowSet.Create(
        [
            new GraphTimeWindow(
                s_ready.AddTicks(start),
                end is { } limit
                    ? s_ready.AddTicks(limit)
                    : null),
        ]));

    // WHY: Unbudgeted executions leave the budget counter inactive. The independent ledger still
    // records every retained role and release, including a failed late-departure proof.
    private static GraphJourneyDiagnostics Observe() => new() { Observations = new GraphExecutionObservations() };

    private static GraphJourneyRequest Request(
        int latest,
        int deadline
    ) => new(
        s_ready,
        GraphJourneyStartMode.AtOrAfter,
        GraphJourneyWaitMode.Allowed,
        GraphJourneyObjective.Fastest,
        latestFirstDeparture: s_ready.AddTicks(latest),
        latestArrival: s_ready.AddTicks(deadline));

    private static ValueTask<GraphJourneyResult<string, int, int>> ExecuteAsync(
        GraphJourneyReadSourceFixture<int> source,
        GraphJourneyRequest request,
        GraphJourneyDiagnostics diagnostics
    ) => new GraphJourneyTraversal<string, int, int>(source, diagnostics: diagnostics)
        .ExecuteAsync(0, 8, request, GraphTraversalDirection.Forward, null, TestContext.Current.CancellationToken);

    private static GraphJourneyReadSourceFixture<int> Create(
        int transferDelay,
        int? transferEnd
    )
    {
        var nodes = new GraphJourneyNodeFacts<int>[9];
        var edges = new JourneyTestEdge<int>[9];

        for (var index = 0; index < nodes.Length; index++)
        {
            nodes[index] = GraphJourneyReadSourceFixture<int>.Node(index);
        }

        for (var index = 0; index < 8; index++)
        {
            var start = index * 10
                + (index == 7
                    ? transferDelay
                    : 0);

            var end = index == 1
                ? transferEnd
                : null;

            edges[index] = new JourneyTestEdge<int>(
                index + 1,
                index,
                index + 1,
                TimeSpan.FromTicks(10),
                Availability: Window(start, end));
        }

        edges[8] = new JourneyTestEdge<int>(9, 0, 8, TimeSpan.FromTicks(320));

        return new GraphJourneyReadSourceFixture<int>(nodes, edges);
    }
}
