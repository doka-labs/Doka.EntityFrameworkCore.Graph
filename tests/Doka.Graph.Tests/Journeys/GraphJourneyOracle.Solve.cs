namespace Doka.Graph.Tests;

internal static partial class GraphJourneyOracle
{
    /// <summary>Returns an optimum, an arbitrary valid witness, or null after complete finite exhaustion.</summary>
    /// <remarks>
    /// Every edge has finite actual availability. This test-only relation has no artificial planning deadline.
    /// It does not predict the production policy for unresolved native range obligations.
    /// </remarks>
    internal static JourneyOracleAnswer? Solve(
        JourneyOracleGraph graph,
        string start,
        string target,
        GraphJourneyRequest request,
        GraphTraversalDirection direction = GraphTraversalDirection.Forward
    )
    {
        if (direction is not (GraphTraversalDirection.Forward or GraphTraversalDirection.Reverse))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        var source = graph.Node(start);
        var destination = graph.Node(target);
        var readiness = request.ReferenceTimeUtc.Ticks;

        if (!source.IsAdmitted
            || !destination.IsAdmitted)
        {
            return null;
        }

        if (graph.NodeComparer.Equals(source.Key, destination.Key)
            && Present(source.Availability, readiness)
            && (request.LatestArrivalUtc is not { } latest || readiness <= latest.Ticks))
        {
            return new JourneyOracleAnswer(request.Objective, readiness, null, 0, []);
        }

        var seed = new Candidate(new State(source.Key, readiness, null, 0), []);
        var pending = new Queue<Candidate>();
        var hops = new Dictionary<State, int>(new StateComparer(graph.NodeComparer)) { [seed.State] = 0 };
        pending.Enqueue(seed);
        JourneyOracleAnswer? winner = null;

        while (pending.TryDequeue(out var candidate))
        {
            var state = candidate.State;

            if (hops[state] != candidate.Steps.Length)
            {
                continue;
            }

            if (state.FirstDeparture is not null
                && graph.NodeComparer.Equals(state.Node, destination.Key))
            {
                var answer = new JourneyOracleAnswer(
                    request.Objective,
                    state.Arrival,
                    state.FirstDeparture,
                    state.TotalWait,
                    candidate.Steps);

                if (request.Objective is GraphJourneyObjective.Existence or GraphJourneyObjective.Any)
                {
                    return answer;
                }

                if (winner is null
                    || answer.PrimaryValue < winner.PrimaryValue
                    || (answer.PrimaryValue == winner.PrimaryValue && answer.HopCount < winner.HopCount))
                {
                    winner = answer;
                }

                continue;
            }

            ExpandAdmittedEdges(
                graph,
                state,
                candidate,
                request,
                direction,
                hops,
                pending);
        }

        return winner;
    }

    /// <summary>Queues every admitted departure over the indexed oracle edges leaving the candidate's node.</summary>
    private static void ExpandAdmittedEdges(
        JourneyOracleGraph graph,
        State state,
        Candidate candidate,
        GraphJourneyRequest request,
        GraphTraversalDirection direction,
        Dictionary<State, int> hops,
        Queue<Candidate> pending
    )
    {
        var node = graph.Node(state.Node);

        // WHY: Visit the indexed oracle edges in order while expanding only admitted outgoing alternatives.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var edgeIndex = 0; edgeIndex < graph.Edges.Count; edgeIndex++)
        {
            var edge = graph.Edges[edgeIndex];

            if (!edge.IsAdmitted
                || !Orient(graph, edge, state.Node, direction, out var to, out var reversed))
            {
                continue;
            }

            var neighbor = graph.Node(to);

            if (!neighbor.IsAdmitted)
            {
                continue;
            }

            EnqueueDepartures(
                edge,
                node,
                neighbor,
                reversed,
                candidate,
                request,
                hops,
                pending);
        }
    }

    private static void EnqueueDepartures(
        JourneyOracleEdge edge,
        JourneyOracleNode node,
        JourneyOracleNode neighbor,
        bool reversed,
        Candidate candidate,
        GraphJourneyRequest request,
        Dictionary<State, int> hops,
        Queue<Candidate> pending
    )
    {
        var state = candidate.State;

        // WHY: Scan indexed availability windows and enumerate their literal departure ticks independently.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var windowIndex = 0; windowIndex < edge.Availability.Count; windowIndex++)
        {
            var window = edge.Availability[windowIndex];
            var first = BigInteger.Max(BigInteger.Max(window.StartInclusive, state.Arrival), 0);
            var last = BigInteger.Min(window.EndExclusive, (BigInteger)DateTime.MaxValue.Ticks + 1);

            for (var departure = first; departure < last; departure++)
            {
                if (!AllowedVisit(node, state, departure, request, out var waiting))
                {
                    continue;
                }

                var duration = Duration(edge, departure);
                var arrival = departure + duration;

                if ((request.LatestArrivalUtc is { } arrivalLimit && arrival > arrivalLimit.Ticks)
                    || !Present(neighbor.Availability, arrival)
                    || ((edge.AvailabilityRule ?? request.EdgeAvailabilityRule) is GraphEdgeAvailabilityRule.Throughout
                        && !Covered(edge.Availability, departure, arrival)))
                {
                    continue;
                }

                var firstDeparture = state.FirstDeparture ?? (long)departure;
                var next = new State(neighbor.Key, arrival, firstDeparture, waiting);
                var nextHops = checked(candidate.Steps.Length + 1);

                if (hops.TryGetValue(next, out var previousHops)
                    && previousHops <= nextHops)
                {
                    continue;
                }

                // WHY: Tiny oracle paths are copied deliberately, independently of the production arena.
                var steps = new JourneyOracleStep[nextHops];
                Array.Copy(candidate.Steps, steps, candidate.Steps.Length);
                steps[^1] = new JourneyOracleStep(edge.Key, reversed);

                hops[next] = nextHops;
                pending.Enqueue(new Candidate(next, steps));
            }
        }
    }

    /// <summary>Adapts literal declarations to actual A sources without using them for expected semantics.</summary>
    /// <remarks>Checked conversions expose raw values outside A's representation without approximating them.</remarks>
    internal static GraphJourneyReadSourceFixture<string> CreateSource(
        JourneyOracleGraph graph
    )
    {
        if (graph.GraphKey != "fixture")
        {
            throw new ArgumentException("The existing A source has the fixed graph key fixture.", nameof(graph));
        }

        var nodes = new GraphJourneyNodeFacts<string>[graph.Nodes.Count];

        for (var index = 0; index < nodes.Length; index++)
        {
            var node = graph.Nodes[index];
            nodes[index] = GraphJourneyReadSourceFixture<string>.Node(
                node.Key,
                Availability(node.Availability),
                node.MinimumTransferTicks is { } minimum
                    ? TimeSpan.FromTicks(minimum)
                    : null,
                node.MaximumStayTicks is { } maximum
                    ? TimeSpan.FromTicks(maximum)
                    : null,
                node.IsAdmitted);
        }

        var edges = new JourneyTestEdge<string>[graph.Edges.Count];

        for (var index = 0; index < edges.Length; index++)
        {
            var edge = graph.Edges[index];
            var contributions = new GraphDurationContribution[edge.Sections.Count];

            for (var sectionIndex = 0; sectionIndex < contributions.Length; sectionIndex++)
            {
                var section = edge.Sections[sectionIndex];
                contributions[sectionIndex] = new GraphDurationContribution(
                    new GraphJourneyTemporalRange(section.Domain.StartInclusive, section.Domain.EndExclusive),
                    new GraphDurationFunction(
                        checked((Int128)section.Intercept),
                        checked((long)section.Slope),
                        section.Denominator),
                    0);
            }

            edges[index] = new JourneyTestEdge<string>(
                edge.Key,
                edge.Source,
                edge.Target,
                DurationSource: new JourneyLiteralDurations(contributions),
                Availability: Availability(edge.Availability),
                AvailabilityRule: edge.AvailabilityRule,
                Kind: edge.Kind,
                IsAdmitted: edge.IsAdmitted);
        }

        return new GraphJourneyReadSourceFixture<string>(
            nodes,
            edges,
            new GraphRules(graph.Kind, graph.AllowSelfLoops, graph.IsMultigraph),
            graph.NodeComparer);
    }

    private static JourneyLiteralAvailability? Availability(
        IReadOnlyList<JourneyOracleWindow>? windows
    )
    {
        if (windows is null)
        {
            return null;
        }

        var ranges = new GraphJourneyTemporalRange[windows.Count];

        for (var index = 0; index < ranges.Length; index++)
        {
            ranges[index] = new GraphJourneyTemporalRange(windows[index].StartInclusive, windows[index].EndExclusive);
        }

        return new JourneyLiteralAvailability(ranges);
    }

    private static bool AllowedVisit(
        JourneyOracleNode node,
        State state,
        BigInteger departure,
        GraphJourneyRequest request,
        out BigInteger totalWaiting
    )
    {
        totalWaiting = state.TotalWait;

        if (!Present(node.Availability, departure))
        {
            return false;
        }

        if (state.FirstDeparture is null)
        {
            return departure >= request.ReferenceTimeUtc.Ticks
                && (request.StartMode is not GraphJourneyStartMode.Exact || departure == request.ReferenceTimeUtc.Ticks)
                && (request.LatestFirstDepartureUtc is not { } limit || departure <= limit.Ticks);
        }

        var wait = departure - state.Arrival;
        totalWaiting += wait;

        return wait >= 0
            && (request.WaitMode is not GraphJourneyWaitMode.Forbidden || wait == 0)
            && (node.MinimumTransferTicks is not { } minimum || wait >= minimum)
            && (node.MaximumStayTicks is not { } maximum || wait <= maximum)
            && (request.MaximumWaitPerVisit is not { } perVisit || wait <= perVisit.Ticks)
            && (request.MaximumTotalWait is not { } total || totalWaiting <= total.Ticks)
            && Covered(node.Availability, state.Arrival, departure + 1);
    }

    private static bool Orient(
        JourneyOracleGraph graph,
        JourneyOracleEdge edge,
        string node,
        GraphTraversalDirection direction,
        out string to,
        out bool reversed
    )
    {
        var fromSource = graph.NodeComparer.Equals(node, edge.Source);
        var fromTarget = graph.NodeComparer.Equals(node, edge.Target);
        var forward = edge.Kind is EdgeKind.Undirected || direction is GraphTraversalDirection.Forward;
        var reverse = edge.Kind is EdgeKind.Undirected || direction is GraphTraversalDirection.Reverse;

        if (forward && fromSource)
        {
            to = edge.Target;
            reversed = false;

            return true;
        }

        if (reverse && fromTarget)
        {
            to = edge.Source;
            reversed = true;

            return true;
        }

        to = string.Empty;
        reversed = false;

        return false;
    }

    private static BigInteger Duration(
        JourneyOracleEdge edge,
        BigInteger departure
    )
    {
        BigInteger numerator = 0;
        long denominator = 1;
        var found = false;

        // WHY: Inspect indexed duration sections directly until the literal departure selects a section.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < edge.Sections.Count; index++)
        {
            var section = edge.Sections[index];

            if (departure < section.Domain.StartInclusive
                || departure >= section.Domain.EndExclusive)
            {
                continue;
            }

            var value = section.Intercept + section.Slope * departure;

            if (value.Sign < 0)
            {
                throw new InvalidOperationException("A literal oracle departure has a negative raw duration.");
            }

            if (found && numerator * section.Denominator != value * denominator)
            {
                throw new InvalidOperationException("A literal oracle departure has conflicting raw durations.");
            }

            numerator = value;
            denominator = section.Denominator;
            found = true;
        }

        if (!found)
        {
            throw new InvalidOperationException("A literal oracle departure has no raw duration.");
        }

        // WHY: Mathematical integer division after adding q-1 is independent of the production rounding owner.
        return (numerator + denominator - 1) / denominator;
    }

    private static bool Present(
        IReadOnlyList<JourneyOracleWindow>? windows,
        BigInteger instant
    )
    {
        if (windows is null)
        {
            return true;
        }

        // WHY: Search the indexed windows directly and return as soon as one contains the instant.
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
}
