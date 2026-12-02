namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOracleSelfTests
{
    /// <summary>Distinguishes actual duration from earliest arrival without counting initial delay.</summary>
    [Theory]
    [InlineData(GraphJourneyObjective.EarliestArrival, 4, 4, 2)]
    [InlineData(GraphJourneyObjective.Fastest, 6, 1, 1)]
    public void Solve_LiteralObjectives_SelectTheirOwnTimeAndHopPair(
        GraphJourneyObjective objective,
        long arrival,
        long duration,
        int hops
    )
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("B"), new JourneyOracleNode("T")],
            [Edge(11, "S", "B", 0, 1, 2), Edge(12, "B", "T", 2, 3, 2), Edge(13, "S", "T", 5, 6, 1)]);

        var request = Request(objective, GraphJourneyStartMode.AtOrAfter);

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(arrival, actual.ArrivalTicks);
        Assert.Equal(duration, actual.DurationTicks);
        Assert.Equal(hops, actual.HopCount);
        Assert.Equal(BigInteger.Zero, actual.TotalWaitingTicks);
    }

    /// <summary>Closes a zero cycle while retaining a useful positive no-wait return to the source.</summary>
    [Fact]
    public void Solve_APositive_ReturnCanReachALaterOpeningWithoutResettingFirstDeparture()
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("B"), new JourneyOracleNode("T")],
            [
                Edge(10, "S", "S", 0, 3, 0), Edge(11, "S", "B", 0, 3, 1),
                Edge(12, "B", "S", 0, 3, 1), Edge(13, "S", "T", 2, 3, 0),
            ]);

        var request = Request(GraphJourneyObjective.Fastest);

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(2, actual.ArrivalTicks);
        Assert.Equal(0, actual.FirstDepartureTicks);
        Assert.Equal(2, actual.DurationTicks);
        Assert.Equal(3, actual.HopCount);
        Assert.Equal(11, actual.Steps[0].EdgeKey);
        Assert.Equal(12, actual.Steps[1].EdgeKey);
        Assert.Equal(13, actual.Steps[2].EdgeKey);
    }

    /// <summary>Retains different wait histories at the same node, arrival, departure and hop count.</summary>
    [Fact]
    public void Solve_SameArrivalPrefixesWithDifferentTotal_WaitHaveDifferentFutures()
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode("B"), new JourneyOracleNode("C"),
                new JourneyOracleNode("T"),
            ],
            [
                Edge(11, "S", "B", 0, 1, 0), Edge(12, "S", "B", 0, 1, 1),
                Edge(15, "B", "C", 1, 2, 0), Edge(16, "C", "T", 2, 3, 0),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest,
            maximumTotalWait: TimeSpan.FromTicks(1));

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(2, actual.ArrivalTicks);
        Assert.Equal(BigInteger.One, actual.TotalWaitingTicks);
        Assert.Equal(3, actual.HopCount);
        Assert.Equal(12, actual.Steps[0].EdgeKey);
    }

    /// <summary>Retains distinct first departures when a non-FIFO plateau reaches one intermediate tick.</summary>
    [Fact]
    public void Solve_SameArrivalPrefixes_KeepTheFirstDepartureNeededByFastest()
    {
        // Arrange
        var domain = new JourneyOracleWindow(0, 2);
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("B"), new JourneyOracleNode("T")],
            [
                new JourneyOracleEdge(11, "S", "B", [domain], [new JourneyOracleSection(domain, 2, -1, 1)]),
                Edge(12, "B", "T", 2, 3, 1),
            ]);

        var request = Request(GraphJourneyObjective.Fastest, GraphJourneyStartMode.AtOrAfter);

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(3, actual.ArrivalTicks);
        Assert.Equal(1, actual.FirstDepartureTicks);
        Assert.Equal(2, actual.DurationTicks);
        Assert.Equal(2, actual.HopCount);
    }

    /// <summary>Checks every visit tick, including a gap whose two endpoints are individually available.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Solve_AdjacentNodeWindows_AllowAStayButAMissingInteriorTickDoesNot(
        bool gap
    )
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode(
                    "B",
                    [
                        new JourneyOracleWindow(0, 1), new JourneyOracleWindow(
                            gap
                                ? 2
                                : 1,
                            3),
                    ]),
                new JourneyOracleNode("T"),
            ],
            [Edge(11, "S", "B", 0, 1, 0), Edge(12, "B", "T", 2, 3, 0)]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival);

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.Equal(!gap, actual is not null);
    }

    /// <summary>Preserves original directed orientation while reversing the query direction explicitly.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Solve_ADirectedOriginal_CanBeTraversedBackwardsOnlyByTheReverseQuery(
        bool reverse
    )
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("T")],
            [Edge(11, "S", "T", 0, 1, 1)]);

        var request = Request(GraphJourneyObjective.EarliestArrival);

        // Act
        var actual = GraphJourneyOracle.Solve(
            graph,
            "T",
            "S",
            request,
            reverse
                ? GraphTraversalDirection.Reverse
                : GraphTraversalDirection.Forward);

        // Assert
        Assert.Equal(reverse, actual is not null);

        if (actual is not null)
        {
            Assert.Equal(11, actual.Steps[0].EdgeKey);
            Assert.True(actual.Steps[0].IsReversed);
        }
    }

    /// <summary>Chooses an independent parallel undirected original without rewriting its stored endpoints.</summary>
    [Fact]
    public void Solve_MixedParallelOriginals_KeepTheirOwnIdentityAndOrientation()
    {
        // Arrange
        var faster = Edge(12, "T", "S", 0, 1, 1) with { Kind = EdgeKind.Undirected };
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("T")],
            [Edge(11, "S", "T", 0, 1, 2), faster],
            GraphKind.Mixed);

        var request = Request(GraphJourneyObjective.EarliestArrival);

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(BigInteger.One, actual.ArrivalTicks);
        Assert.Equal(12, actual.Steps[0].EdgeKey);
        Assert.True(actual.Steps[0].IsReversed);
    }

    /// <summary>Rounds each half-tick traversal independently instead of rounding their summed raw cost.</summary>
    [Fact]
    public void Solve_RawRationals_AreCeiledOncePerActualEdge()
    {
        // Arrange
        var first = new JourneyOracleWindow(0, 1);
        var second = new JourneyOracleWindow(1, 2);
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("B"), new JourneyOracleNode("T")],
            [
                new JourneyOracleEdge(11, "S", "B", [first], [new JourneyOracleSection(first, 1, 0, 2)]),
                new JourneyOracleEdge(12, "B", "T", [second], [new JourneyOracleSection(second, 1, 0, 2)]),
            ]);

        var request = Request(GraphJourneyObjective.Fastest);

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(2, actual.ArrivalTicks);
        Assert.Equal(2, actual.DurationTicks);
        Assert.Equal(2, actual.HopCount);
    }

    /// <summary>Rejects raw negatives and disagreement even when an upward ceiling would hide them.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Solve_InvalidRawData_CannotBeHiddenByRounding(
        bool negative
    )
    {
        // Arrange
        var domain = new JourneyOracleWindow(0, 1);
        JourneyOracleSection[] sections = negative
            ? [new JourneyOracleSection(domain, -1, 0, 2)]
            : [new JourneyOracleSection(domain, 1, 0, 2), new JourneyOracleSection(domain, 3, 0, 4)];

        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("T")],
            [new JourneyOracleEdge(11, "S", "T", [domain], sections)]);

        var request = Request(GraphJourneyObjective.EarliestArrival);

        // Act
        var error = Record.Exception(() => GraphJourneyOracle.Solve(graph, "S", "T", request));

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains(
            negative
                ? "negative raw duration"
                : "conflicting raw durations",
            failure.Message);
    }

    /// <summary>Checks the source-equals-target exemption from a latest first-departure bound.</summary>
    [Fact]
    public void Solve_AZeroEdgeAnswer_HasNoActualDeparture()
    {
        // Arrange
        var graph = new JourneyOracleGraph([new JourneyOracleNode("S", [new JourneyOracleWindow(0, 3)])], []);
        var request = new GraphJourneyRequest(
            Utc(2),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.Fastest,
            latestFirstDeparture: Utc(1),
            latestArrival: Utc(2));

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "S", request);

        // Assert
        Assert.NotNull(actual);
        Assert.Null(actual.FirstDepartureTicks);
        Assert.Equal(2, actual.ArrivalTicks);
        Assert.Equal(BigInteger.Zero, actual.DurationTicks);
        Assert.Equal(0, actual.HopCount);
    }

    /// <summary>Distinguishes departure membership from occupancy and preserves excluded arrival endpoints.</summary>
    [Theory]
    [InlineData(false, 2, 0, true)]
    [InlineData(true, 1, 0, true)]
    [InlineData(true, 2, 0, false)]
    [InlineData(true, 0, 0, true)]
    [InlineData(true, 0, 1, false)]
    public void Solve_EdgeOccupancy_KeepsDepartureMembershipAndAllowsArrivalAtItsExcludedEnd(
        bool throughout,
        long duration,
        long start,
        bool exists
    )
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("T")],
            [Edge(11, "S", "T", 0, 1, duration)]);

        var request = new GraphJourneyRequest(
            Utc(start),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival,
            edgeAvailabilityRule: throughout
                ? GraphEdgeAvailabilityRule.Throughout
                : GraphEdgeAvailabilityRule.AtDeparture);

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.Equal(exists, actual is not null);
    }

    /// <summary>Rejects a target's excluded endpoint even when edge occupancy permits that arrival.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Solve_TargetMembership_RemainsRequiredAtTheActualArrival(
        bool targetCloses
    )
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode(
                    "T",
                    targetCloses
                        ? [new JourneyOracleWindow(0, 1)]
                        : null),
            ],
            [Edge(11, "S", "T", 0, 1, 1)]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival,
            edgeAvailabilityRule: GraphEdgeAvailabilityRule.Throughout);

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.Equal(!targetCloses, actual is not null);
    }

    /// <summary>Combines the two inclusive first-departure and arrival limits independently.</summary>
    [Theory]
    [InlineData(2, 3, true)]
    [InlineData(1, 3, false)]
    [InlineData(2, 2, false)]
    public void Solve_InclusiveRequestLimits_AreConjoined(
        long departureLimit,
        long arrivalLimit,
        bool exists
    )
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("T")],
            [Edge(11, "S", "T", 2, 3, 1)]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival,
            latestFirstDeparture: Utc(departureLimit),
            latestArrival: Utc(arrivalLimit));

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.Equal(exists, actual is not null);
    }

    /// <summary>Applies hop ties only after the requested primary time has been minimized.</summary>
    [Fact]
    public void Solve_ABetterPrimaryValue_BeatsFewerHopsAndThenHopsBreakATimeTie()
    {
        // Arrange
        var domain = new JourneyOracleWindow(0, 2);
        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode("B"), new JourneyOracleNode("C"),
                new JourneyOracleNode("T"),
            ],
            [
                Edge(10, "S", "T", 0, 1, 3), Edge(11, "S", "B", 0, 1, 1),
                Edge(12, "B", "C", 1, 2, 0), Edge(13, "S", "C", 0, 1, 0),
                new JourneyOracleEdge(14, "C", "T", [domain], [new JourneyOracleSection(domain, 2, -1, 1)]),
            ]);

        var request = Request(GraphJourneyObjective.EarliestArrival);

        // Act
        var actual = GraphJourneyOracle.Solve(graph, "S", "T", request);

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(2, actual.ArrivalTicks);
        Assert.Equal(2, actual.HopCount);
        Assert.Equal(13, actual.Steps[0].EdgeKey);
        Assert.Equal(14, actual.Steps[1].EdgeKey);
    }
}
