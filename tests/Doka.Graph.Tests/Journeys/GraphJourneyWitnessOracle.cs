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
            AssertEmptyJourney(graph, source, destination, request, journey);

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
            AssertStepIdentity(
                graph,
                node,
                original,
                step,
                previousArrival,
                departure,
                arrival);

            var next = AssertTraversedEdge(graph, node, original, step, direction, arrival);

            if (index == 0)
            {
                AssertFirstDeparture(request, step, readiness, departure);
            }
            else
            {
                var waiting = departure - previousArrival;
                totalWaiting += waiting;
                AssertTransfer(request, node, step, previousArrival, departure, waiting);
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

    /// <summary>Checks that the step follows its edge in an allowed direction and returns the node it reaches.</summary>
    private static JourneyOracleNode AssertTraversedEdge(
        JourneyOracleGraph graph,
        JourneyOracleNode node,
        JourneyOracleEdge original,
        GraphJourneyStep<string, string, int> step,
        GraphTraversalDirection direction,
        BigInteger arrival
    )
    {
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

        return next;
    }

    private static void AssertEmptyJourney(
        JourneyOracleGraph graph,
        JourneyOracleNode source,
        JourneyOracleNode destination,
        GraphJourneyRequest request,
        GraphJourney<string, string, int> journey
    )
    {
        var readiness = request.ReferenceTimeUtc.Ticks;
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
    }

    private static void AssertStepIdentity(
        JourneyOracleGraph graph,
        JourneyOracleNode node,
        JourneyOracleEdge original,
        GraphJourneyStep<string, string, int> step,
        BigInteger previousArrival,
        BigInteger departure,
        BigInteger arrival
    )
    {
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
    }

    private static void AssertFirstDeparture(
        GraphJourneyRequest request,
        GraphJourneyStep<string, string, int> step,
        long readiness,
        BigInteger departure
    )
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

    private static void AssertTransfer(
        GraphJourneyRequest request,
        JourneyOracleNode node,
        GraphJourneyStep<string, string, int> step,
        BigInteger previousArrival,
        BigInteger departure,
        BigInteger waiting
    )
    {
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
