namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContinuationTests
{
    /// <summary>Finds a delayed direct optimum without enumerating an always-available cycle.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_TargetArrival_FloorBoundsSecondsScaleCycleWithOrWithoutDeadline(
        bool deadline
    )
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromSeconds(10)),
            new JourneyTestEdge<string>(12, "V", "S", TimeSpan.FromSeconds(10)),
            new JourneyTestEdge<string>(13, "S", "T", TimeSpan.Zero, Availability: Windows(20 * Second, 30 * Second)),
            new JourneyTestEdge<string>(14, "V", "V", TimeSpan.Zero),
        ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival,
            latestArrival: deadline
                ? Utc(20 * Second)
                : null);

        // Act
        var result = await Engine(source, GraphJourneyReduction.All)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsOptimal);
        Assert.Equal(
            13,
            Assert.Single(result.Journey!)
                .Edge.Key);

        Assert.Equal(Utc(20 * Second), result.Journey!.FirstDepartureUtc);
        Assert.Equal(Utc(20 * Second), result.Journey.ArrivalUtc);
        Assert.InRange(source.JourneyOpenCalls, 1, 12);
        Closed(source);
    }

    /// <summary>Preserves time-then-hop ordering after each queued key receives the target floor.</summary>
    [Theory]
    [InlineData(GraphJourneyObjective.Existence, 0)]
    [InlineData(GraphJourneyObjective.Any, 0)]
    [InlineData(GraphJourneyObjective.EarliestArrival, 0)]
    [InlineData(GraphJourneyObjective.Fastest, 0)]
    [InlineData(GraphJourneyObjective.Existence, 1)]
    [InlineData(GraphJourneyObjective.Any, 1)]
    [InlineData(GraphJourneyObjective.EarliestArrival, 1)]
    [InlineData(GraphJourneyObjective.Fastest, 1)]
    [InlineData(GraphJourneyObjective.Existence, 2)]
    [InlineData(GraphJourneyObjective.Any, 2)]
    [InlineData(GraphJourneyObjective.EarliestArrival, 2)]
    [InlineData(GraphJourneyObjective.Fastest, 2)]
    public async Task ExecuteAsync_Target_FloorSmallModesMatchReferenceInBothDirectionsAndUndirectedGraphs(
        GraphJourneyObjective objective,
        int mode
    )
    {
        // Arrange
        var reverse = mode == 1;
        var kind = mode == 2
            ? EdgeKind.Undirected
            : EdgeKind.Directed;

        var rules = new GraphRules(
            mode == 2
                ? GraphKind.Undirected
                : GraphKind.Directed,
            true,
            true);

        JourneyTestEdge<string>[] edges =
        [
            new(
                1,
                reverse
                    ? "V"
                    : "S",
                reverse
                    ? "S"
                    : "V",
                TimeSpan.FromTicks(1),
                Kind: kind),
            new(
                2,
                reverse
                    ? "T"
                    : "V",
                reverse
                    ? "V"
                    : "T",
                TimeSpan.FromTicks(1),
                Availability: Windows(5, 6),
                Kind: kind),
            new(
                3,
                reverse
                    ? "T"
                    : "S",
                reverse
                    ? "S"
                    : "T",
                TimeSpan.FromTicks(2),
                Availability: Windows(4, 5),
                Kind: kind),
        ];

        var nodes = new[] { Node("S"), Node("V"), Node("T") };
        var reference = new GraphJourneyReadSourceFixture<string>(nodes, edges, rules);
        var reduced = new GraphJourneyReadSourceFixture<string>(nodes, edges, rules);
        var direction = reverse
            ? GraphTraversalDirection.Reverse
            : GraphTraversalDirection.Forward;

        var request = Request(objective, 5, 8);

        // Act
        var expected = await Engine(reference, GraphJourneyReduction.None)
            .ExecuteAsync(
                "S",
                "T",
                request,
                direction,
                s_bounded,
                TestContext.Current.CancellationToken);

        var actual = await Engine(reduced, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "T",
                request,
                direction,
                s_bounded,
                TestContext.Current.CancellationToken);

        // Assert
        Assert.True(expected.Exists);
        Assert.True(actual.Exists);

        if (objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest)
        {
            Assert.Equal(Utc(6), actual.Journey!.ArrivalUtc);
            Assert.Equal(
                3,
                Assert.Single(actual.Journey)
                    .Edge.Key);

            Assert.Equal(TimeSpan.FromTicks(2), actual.Journey.Duration);
        }

        if (objective is not GraphJourneyObjective.EarliestArrival)
        {
            Assert.Equal(reference.JourneyOpenCalls, reduced.JourneyOpenCalls);
        }

        Closed(reference);
        Closed(reduced);
    }

    /// <summary>Includes an unbounded incoming edge when other target edges start later.</summary>
    [Fact]
    public async Task ExecuteAsync_Target_FloorUnboundedIncomingPreservesAnEarlierTwoHopRoute()
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(1, "S", "V", TimeSpan.FromTicks(1)),
            new JourneyTestEdge<string>(2, "V", "T", TimeSpan.Zero),
            new JourneyTestEdge<string>(3, "S", "T", TimeSpan.Zero, Availability: Windows(4, 5)),
        ]);

        // Act
        var result = await Engine(source, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "T",
                Request(GraphJourneyObjective.EarliestArrival, 5, 8),
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Utc(1), result.Journey!.ArrivalUtc);
        Assert.Equal(2, result.Journey.Count);
        Closed(source);
    }

    /// <summary>A complete negative incoming proof closes the query without unrelated forward expansion.</summary>
    [Fact]
    public async Task ExecuteAsync_Target_FloorEmptyIncomingProvesAbsenceWithoutUnrelatedForwardReads()
    {
        // Arrange
        var sentinel = new InvalidOperationException("ordinary-forward-read");
        GraphJourneyReadSourceFixture<string>? source = null;
        source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            [new JourneyTestEdge<string>(1, "S", "V", TimeSpan.Zero, Availability: Windows(0, 5))])
        {
            BeforeJourneyRead = () =>
            {
                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                if (source!.JourneyOpenCalls >= 3)
                {
                    throw sentinel;
                }
            },
        };

        // Act
        var result = await Engine(source, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "T",
                new GraphJourneyRequest(
                    Utc(0),
                    GraphJourneyStartMode.AtOrAfter,
                    GraphJourneyWaitMode.Allowed,
                    GraphJourneyObjective.EarliestArrival,
                    latestFirstDeparture: Utc(600 * Second),
                    latestArrival: Utc(600 * Second)),
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.Exists);
        Assert.Null(result.Journey);
        Assert.Equal(2, source.JourneyOpenCalls);
        Closed(source);
    }

    /// <summary>An incoming proof failure propagates instead of becoming a completed negative result.</summary>
    [Fact]
    public async Task ExecuteAsync_Target_FloorIncomingFailureCannotCertifyAbsence()
    {
        // Arrange
        var failure = new InvalidOperationException("incoming-proof-failed");
        GraphJourneyReadSourceFixture<string>? source = null;
        source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            [new JourneyTestEdge<string>(1, "S", "V", TimeSpan.Zero, Availability: Windows(0, 5))])
        {
            BeforeJourneyRead = () =>
            {
                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                if (source!.JourneyOpenCalls == 2)
                {
                    throw failure;
                }
            },
        };

        // Act
        var observed = await Record.ExceptionAsync(async () =>
            await Engine(source, GraphJourneyReduction.R6)
                .ExecuteAsync(
                    "S",
                    "T",
                    Request(GraphJourneyObjective.EarliestArrival, 5, 8),
                    options: s_bounded,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(failure, observed);
        Closed(source);
    }

    /// <summary>Skips optional target IO when the whole source already proves time-translation invariance.</summary>
    [Fact]
    public async Task ExecuteAsync_Target_FloorDoesNotActivateOnACertifiedTimeInvariantDefinition()
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(1, "S", "V", TimeSpan.FromTicks(1)),
            new JourneyTestEdge<string>(2, "S", "T", TimeSpan.FromTicks(1)),
        ]);

        // Act
        var result = await Engine(source, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "T",
                Request(GraphJourneyObjective.EarliestArrival, 5, 8),
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Utc(1), result.Journey!.ArrivalUtc);
        Assert.Equal(1, source.JourneyOpenCalls);
        Closed(source);
    }

    /// <summary>Leaves contradictory deadlines and required membership checks at their ordinary authority.</summary>
    [Fact]
    public async Task ExecuteAsync_Target_FloorPreservesDeadlineReferenceAndZeroTargetControls()
    {
        // Arrange
        var source = Source([new JourneyTestEdge<string>(1, "S", "T", TimeSpan.Zero, Availability: Windows(4, 5))]);
        var request = new GraphJourneyRequest(
            Utc(5),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival,
            latestArrival: Utc(4));

        // Act
        var absent = await Engine(source, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        var missing = await Record.ExceptionAsync(async () =>
            await Engine(source, GraphJourneyReduction.R6)
                .ExecuteAsync(
                    "missing",
                    "T",
                    request,
                    options: s_bounded,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken));

        var zero = await Engine(source, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "S",
                Request(GraphJourneyObjective.EarliestArrival, 8, 8),
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(absent.Exists);
        Assert.IsType<GraphReferenceException>(missing);
        Assert.Empty(zero.Journey!);
        Assert.Equal(0, source.JourneyOpenCalls);
        Closed(source);
    }
}
