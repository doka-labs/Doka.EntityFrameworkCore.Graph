namespace Doka.Graph.Tests;

/// <summary>Checks an owned public witness against original literal data without a live read source.</summary>
internal static class GraphJourneyWitnessOracle
{
    /// <summary>Checks identities, traversals, times and bounds after source and search owners are disposed.</summary>
    internal static void AssertValid(
        JourneyOracleGraph graph,
        string start,
        string target,
        GraphJourneyRequest request,
        GraphJourney<string, string, int> journey,
        GraphTraversalDirection direction = GraphTraversalDirection.Forward
    )
    {
        var source = graph.Node(start);
        var destination = graph.Node(target);
        var readiness = request.ReferenceTimeUtc.Ticks;
        Assert.True(direction is GraphTraversalDirection.Forward or GraphTraversalDirection.Reverse);
        Assert.True(source.IsAdmitted);
        Assert.True(destination.IsAdmitted);
        Assert.Equal(source.Key, journey.Start.Key);
        Assert.Equal(destination.Key, journey.End.Key);
        Assert.Equal(graph.GraphKey, journey.Start.Graph.Key);
        Assert.Equal(graph.GraphKey, journey.End.Graph.Key);
        Assert.Equal(request.ReferenceTimeUtc, journey.ReferenceTimeUtc);
        Assert.Equal(DateTimeKind.Utc, journey.ReferenceTimeUtc.Kind);

        if (journey.Count == 0)
        {
            Assert.True(graph.NodeComparer.Equals(source.Key, destination.Key));
            Assert.True(Visible(source.Availability, readiness));
            Assert.Null(journey.FirstDepartureUtc);
            Assert.Equal(readiness, journey.ArrivalUtc.Ticks);
            Assert.Equal(TimeSpan.Zero, journey.Duration);
            Assert.Equal(TimeSpan.Zero, journey.InitialDelay);
            Assert.Equal(TimeSpan.Zero, journey.TotalWaiting);

            if (request.LatestArrivalUtc is { } zeroArrivalLimit)
            {
                Assert.True(readiness <= zeroArrivalLimit.Ticks);
            }

            return;
        }

        var node = source;
        var previousArrival = (BigInteger)readiness;
        BigInteger totalWaiting = 0;
        var firstDeparture = journey[0].DepartureUtc.Ticks;

        for (var index = 0; index < journey.Count; index++)
        {
            var step = journey[index];
            var original = Original(graph, step.Edge.Key);
            var departure = (BigInteger)step.DepartureUtc.Ticks;
            var arrival = (BigInteger)step.ArrivalUtc.Ticks;
            Assert.True(original.IsAdmitted);
            Assert.True(node.IsAdmitted);
            Assert.Equal(node.Key, step.From.Key);
            Assert.Equal(graph.GraphKey, step.From.Graph.Key);
            Assert.Equal(graph.GraphKey, step.To.Graph.Key);
            Assert.Equal(graph.GraphKey, step.Edge.Graph.Key);
            Assert.Equal(original.Source, step.Edge.Source);
            Assert.Equal(original.Target, step.Edge.Target);
            Assert.Equal(original.Kind, step.Edge.Kind);
            Assert.Equal(DateTimeKind.Utc, step.VisitArrivalUtc.Kind);
            Assert.Equal(DateTimeKind.Utc, step.DepartureUtc.Kind);
            Assert.Equal(DateTimeKind.Utc, step.ArrivalUtc.Kind);
            Assert.True(departure >= previousArrival);
            Assert.True(arrival >= departure);
            Assert.True(Visible(node.Availability, departure));
            Assert.True(Visible(original.Availability, departure));

            var forward = original.Kind is EdgeKind.Undirected || direction is GraphTraversalDirection.Forward;
            var reverse = original.Kind is EdgeKind.Undirected || direction is GraphTraversalDirection.Reverse;
            var traversesForward = forward && graph.NodeComparer.Equals(node.Key, original.Source);
            var traversesReverse = reverse && graph.NodeComparer.Equals(node.Key, original.Target);
            Assert.True(traversesForward || traversesReverse);
            var reversed = !traversesForward && traversesReverse;
            var next = graph.Node(
                reversed
                    ? original.Source
                    : original.Target);

            Assert.Equal(reversed, step.IsReversed);
            Assert.Equal(next.Key, step.To.Key);
            Assert.True(next.IsAdmitted);
            Assert.True(Visible(next.Availability, arrival));

            if (index == 0)
            {
                Assert.Equal(departure, step.VisitArrivalUtc.Ticks);
                Assert.Equal(TimeSpan.Zero, step.Waiting);
                Assert.True(departure >= readiness);

                if (request.StartMode is GraphJourneyStartMode.Exact)
                {
                    Assert.Equal(readiness, departure);
                }

                if (request.LatestFirstDepartureUtc is { } departureLimit)
                {
                    Assert.True(departure <= departureLimit.Ticks);
                }
            }
            else
            {
                var waiting = departure - previousArrival;
                totalWaiting += waiting;
                Assert.Equal(previousArrival, step.VisitArrivalUtc.Ticks);
                Assert.Equal(waiting, step.Waiting.Ticks);

                if (request.WaitMode is GraphJourneyWaitMode.Forbidden)
                {
                    Assert.Equal(BigInteger.Zero, waiting);
                }

                if (node.MinimumTransferTicks is { } minimum)
                {
                    Assert.True(waiting >= minimum);
                }

                if (node.MaximumStayTicks is { } maximum)
                {
                    Assert.True(waiting <= maximum);
                }

                if (request.MaximumWaitPerVisit is { } perVisit)
                {
                    Assert.True(waiting <= perVisit.Ticks);
                }

                // WHY: This independent checker uses literal ticks, not the oracle solver's coverage sweep.
                AssertEveryTick(node.Availability, previousArrival, departure + 1);
            }

            if (request.MaximumTotalWait is { } total)
            {
                Assert.True(totalWaiting <= total.Ticks);
            }

            if ((original.AvailabilityRule ?? request.EdgeAvailabilityRule) is GraphEdgeAvailabilityRule.Throughout)
            {
                AssertEveryTick(original.Availability, departure, arrival);
            }

            Assert.Equal(RoundedDuration(original, departure), arrival - departure);
            Assert.Equal(arrival - departure, step.Duration.Ticks);
            previousArrival = arrival;
            node = next;
        }

        Assert.Equal(destination.Key, node.Key);
        Assert.Equal(firstDeparture, journey.FirstDepartureUtc?.Ticks);
        Assert.Equal(previousArrival, journey.ArrivalUtc.Ticks);
        Assert.Equal(previousArrival - firstDeparture, journey.Duration.Ticks);
        Assert.Equal(firstDeparture - readiness, journey.InitialDelay.Ticks);
        Assert.Equal(totalWaiting, journey.TotalWaiting.Ticks);

        if (request.LatestArrivalUtc is { } arrivalLimit)
        {
            Assert.True(previousArrival <= arrivalLimit.Ticks);
        }
    }

    /// <summary>Compares the promised primary time and hop optimum without selecting a canonical tied route.</summary>
    internal static void AssertOptimal(
        JourneyOracleGraph graph,
        string start,
        string target,
        GraphJourneyRequest request,
        JourneyOracleAnswer expected,
        GraphJourney<string, string, int> journey,
        GraphTraversalDirection direction = GraphTraversalDirection.Forward
    )
    {
        Assert.True(request.Objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest);
        Assert.Equal(request.Objective, expected.Objective);
        AssertValid(graph, start, target, request, journey, direction);
        var actualPrimary = request.Objective is GraphJourneyObjective.Fastest
            ? (BigInteger)journey.Duration.Ticks
            : journey.ArrivalUtc.Ticks;

        Assert.Equal(expected.PrimaryValue, actualPrimary);
        Assert.Equal(expected.HopCount, journey.Count);
    }

    private static JourneyOracleEdge Original(
        JourneyOracleGraph graph,
        int key
    )
    {
        // WHY: Search the indexed original edges directly until the requested witness key is found.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < graph.Edges.Count; index++)
        {
            if (graph.Edges[index].Key == key)
            {
                return graph.Edges[index];
            }
        }

        throw new InvalidOperationException("The witness uses an undeclared original edge.");
    }

    private static BigInteger RoundedDuration(
        JourneyOracleEdge edge,
        BigInteger departure
    )
    {
        // WHY: Recompute raw validity and ceiling instead of trusting the solver's answer or duration helper.
        BigInteger? numerator = null;
        long denominator = 1;

        // WHY: Inspect indexed sections directly to compute the witness duration independently.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < edge.Sections.Count; index++)
        {
            var section = edge.Sections[index];

            if (departure >= section.Domain.StartInclusive
                && departure < section.Domain.EndExclusive)
            {
                var raw = section.Intercept + section.Slope * departure;
                Assert.True(raw >= 0);

                if (numerator is { } previous)
                {
                    Assert.Equal(previous * section.Denominator, raw * denominator);
                }

                numerator = raw;
                denominator = section.Denominator;
            }
        }

        Assert.NotNull(numerator);
        var whole = BigInteger.DivRem(numerator.GetValueOrDefault(), denominator, out var remainder);

        return remainder.IsZero
            ? whole
            : whole + 1;
    }

    private static bool Visible(
        IReadOnlyList<JourneyOracleWindow>? windows,
        BigInteger instant
    )
    {
        if (windows is null)
        {
            return true;
        }

        // WHY: Search the indexed literal windows directly until one contains the witness instant.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < windows.Count; index++)
        {
            if (windows[index].StartInclusive <= instant
                && instant < windows[index].EndExclusive)
            {
                return true;
            }
        }

        return false;
    }

    private static void AssertEveryTick(
        IReadOnlyList<JourneyOracleWindow>? windows,
        BigInteger start,
        BigInteger endExclusive
    )
    {
        if (windows is null)
        {
            return;
        }

        for (var instant = start; instant < endExclusive; instant++)
        {
            Assert.True(Visible(windows, instant));
        }
    }
}

/// <summary>Pins witness checks against valid data and isolated violations accepted by the result containers.</summary>
public sealed class GraphJourneyWitnessOracleSelfTests
{
    /// <summary>Verifies the checker consumes original facts rather than trusting consistent metadata.</summary>
    [Theory]
    [InlineData("none")]
    [InlineData("duration")]
    [InlineData("scope")]
    [InlineData("orientation")]
    [InlineData("forbidden-wait")]
    [InlineData("deadline")]
    public void AssertValid_Independently_DetectsIsolatedWitnessCorruption(
        string corruption
    )
    {
        // Arrange
        var domain = new JourneyOracleWindow(0, 4);
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("B"), new JourneyOracleNode("T")],
            [
                new JourneyOracleEdge(11, "S", "B", [domain], [new JourneyOracleSection(domain, 1, 0, 1)]),
                new JourneyOracleEdge(12, "B", "T", [domain], [new JourneyOracleSection(domain, 1, 0, 1)]),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival,
            latestArrival: corruption == "deadline"
                ? Utc(1)
                : null);

        var address = new GraphReference<string>("fixture");
        var firstAddress = corruption == "scope"
            ? new GraphReference<string>("other")
            : address;

        var secondDeparture = corruption == "forbidden-wait"
            ? 2
            : 1;

        var finalArrival = corruption == "duration"
            ? secondDeparture
            : secondDeparture + 1;

        var first = new GraphStep<string, string, int>(
            firstAddress,
            "S",
            "B",
            11,
            EdgeKind.Directed,
            corruption == "orientation");

        var second = new GraphStep<string, string, int>(address, "B", "T", 12, EdgeKind.Directed, false);
        var actual = new GraphJourney<string, string, int>(
            new NodeReference<string, string>(address, "S"),
            Utc(0),
            [
                new GraphJourneyStep<string, string, int>(first, Utc(0), Utc(0), Utc(1)),
                new GraphJourneyStep<string, string, int>(second, Utc(1), Utc(secondDeparture), Utc(finalArrival)),
            ]);

        // Act
        var error = Record.Exception(() => GraphJourneyWitnessOracle.AssertValid(graph, "S", "T", request, actual));

        // Assert
        Assert.Equal(corruption == "none", error is null);
    }

    /// <summary>Accepts a different optimal branch while rejecting a valid but slower journey.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AssertOptimal_FastestOptimality_DoesNotImposeAnAbsoluteArrivalOrCanonicalTie(
        bool optimal
    )
    {
        // Arrange
        var early = new JourneyOracleWindow(0, 1);
        var late = new JourneyOracleWindow(2, 3);
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("T")],
            [
                new JourneyOracleEdge(11, "S", "T", [early], [new JourneyOracleSection(early, 1, 0, 1)]),
                new JourneyOracleEdge(12, "S", "T", [late], [new JourneyOracleSection(late, 1, 0, 1)]),
                new JourneyOracleEdge(13, "S", "T", [late], [new JourneyOracleSection(late, 2, 0, 1)]),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.Fastest);

        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request)
            ?? throw new InvalidOperationException("The literal reference must have an optimum.");

        var address = new GraphReference<string>("fixture");
        var edge = new GraphStep<string, string, int>(
            address,
            "S",
            "T",
            optimal
                ? 12
                : 13,
            EdgeKind.Directed,
            false);

        var actual = new GraphJourney<string, string, int>(
            new NodeReference<string, string>(address, "S"),
            Utc(0),
            [
                new GraphJourneyStep<string, string, int>(
                    edge,
                    Utc(2),
                    Utc(2),
                    Utc(
                        optimal
                            ? 3
                            : 4)),
            ]);

        // Act
        var error = Record.Exception(() =>
            GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, actual));

        // Assert
        Assert.Equal(optimal, error is null);
    }

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
