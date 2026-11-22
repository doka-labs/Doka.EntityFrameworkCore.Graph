namespace Doka.Graph.Tests;

/// <summary>Describes one finite, half-open literal window without normalizing its position or width.</summary>
internal readonly record struct JourneyOracleWindow
{
    internal JourneyOracleWindow(
        long startInclusive,
        long endExclusive
    )
    {
        if (startInclusive >= endExclusive)
        {
            throw new ArgumentException("A literal oracle window must be positive.");
        }

        StartInclusive = startInclusive;
        EndExclusive = endExclusive;
    }

    internal long StartInclusive { get; }

    internal long EndExclusive { get; }
}

/// <summary>Declares the literal rational duration (Intercept + Slope * departure) / Denominator.</summary>
internal readonly record struct JourneyOracleSection(
    JourneyOracleWindow Domain,
    BigInteger Intercept,
    BigInteger Slope,
    long Denominator
);

/// <summary>Declares admission, optional availability and visit limits independently of a source.</summary>
internal sealed record JourneyOracleNode(
    string Key,
    IReadOnlyList<JourneyOracleWindow>? Availability = null,
    long? MinimumTransferTicks = null,
    long? MaximumStayTicks = null,
    bool IsAdmitted = true
);

/// <summary>Declares one original edge; availability is a finite part of the actual test data.</summary>
internal sealed record JourneyOracleEdge(
    int Key,
    string Source,
    string Target,
    IReadOnlyList<JourneyOracleWindow> Availability,
    IReadOnlyList<JourneyOracleSection> Sections,
    EdgeKind Kind = EdgeKind.Directed,
    GraphEdgeAvailabilityRule? AvailabilityRule = null,
    bool IsAdmitted = true
);

/// <summary>Owns a tiny closed literal graph; no search horizon is added to its declared availability.</summary>
internal sealed class JourneyOracleGraph
{
    private readonly Dictionary<string, JourneyOracleNode> _nodes;

    internal JourneyOracleGraph(
        IReadOnlyList<JourneyOracleNode> nodes,
        IReadOnlyList<JourneyOracleEdge> edges,
        GraphKind kind = GraphKind.Directed,
        bool allowSelfLoops = true,
        bool isMultigraph = true,
        IEqualityComparer<string>? nodeComparer = null,
        string graphKey = "fixture"
    )
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(graphKey);

        if (kind is not (GraphKind.Directed or GraphKind.Undirected or GraphKind.Mixed))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        NodeComparer = nodeComparer ?? StringComparer.Ordinal;
        _nodes = new Dictionary<string, JourneyOracleNode>(NodeComparer);
        var copiedNodes = new JourneyOracleNode[nodes.Count];

        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index];

            if (node.MinimumTransferTicks is < 0
                || node.MaximumStayTicks is < 0)
            {
                throw new ArgumentException("Literal node limits must be nonnegative.", nameof(nodes));
            }

            copiedNodes[index] = node with { Availability = Copy(node.Availability) };
            _nodes.Add(node.Key, copiedNodes[index]);
        }

        var copiedEdges = new JourneyOracleEdge[edges.Count];
        var keys = new HashSet<int>();

        for (var index = 0; index < edges.Count; index++)
        {
            var edge = edges[index];
            var source = Node(edge.Source);
            var target = Node(edge.Target);

            if (!keys.Add(edge.Key)
                || edge.Kind is not (EdgeKind.Directed or EdgeKind.Undirected)
                || edge.AvailabilityRule is not (null
                    or GraphEdgeAvailabilityRule.AtDeparture
                    or GraphEdgeAvailabilityRule.Throughout)
                || (kind is GraphKind.Directed && edge.Kind is not EdgeKind.Directed)
                || (kind is GraphKind.Undirected && edge.Kind is not EdgeKind.Undirected)
                || (!allowSelfLoops && NodeComparer.Equals(source.Key, target.Key)))
            {
                throw new ArgumentException("The literal originals violate their declared structure.", nameof(edges));
            }

            var sections = new JourneyOracleSection[edge.Sections.Count];

            for (var sectionIndex = 0; sectionIndex < sections.Length; sectionIndex++)
            {
                var section = edge.Sections[sectionIndex];

                if (section.Denominator <= 0)
                {
                    throw new ArgumentException("A literal rational denominator must be positive.", nameof(edges));
                }

                sections[sectionIndex] = section;
            }

            copiedEdges[index] = edge with
            {
                Source = source.Key,
                Target = target.Key,
                Availability = Copy(edge.Availability)!,
                Sections = Array.AsReadOnly(sections),
            };
        }

        Kind = kind;
        AllowSelfLoops = allowSelfLoops;
        IsMultigraph = isMultigraph;
        GraphKey = graphKey;
        Nodes = Array.AsReadOnly(copiedNodes);
        Edges = Array.AsReadOnly(copiedEdges);
    }

    internal IReadOnlyList<JourneyOracleNode> Nodes { get; }

    internal IReadOnlyList<JourneyOracleEdge> Edges { get; }

    internal GraphKind Kind { get; }

    internal bool AllowSelfLoops { get; }

    internal bool IsMultigraph { get; }

    internal string GraphKey { get; }

    internal IEqualityComparer<string> NodeComparer { get; }

    /// <summary>Resolves a required literal key to its independently declared canonical population member.</summary>
    internal JourneyOracleNode Node(
        string key
    ) => _nodes.TryGetValue(key, out var node)
        ? node
        : throw new ArgumentException("A required literal node is undeclared.", nameof(key));

    private static ReadOnlyCollection<JourneyOracleWindow>? Copy(
        IReadOnlyList<JourneyOracleWindow>? windows
    )
    {
        if (windows is null)
        {
            return null;
        }

        var copy = new JourneyOracleWindow[windows.Count];

        for (var index = 0; index < copy.Length; index++)
        {
            copy[index] = windows[index];
        }

        return Array.AsReadOnly(copy);
    }
}

/// <summary>Retains original identity and literal computed timing for one independent expected traversal.</summary>
internal readonly record struct JourneyOracleStep(
    int EdgeKey,
    string From,
    string To,
    bool IsReversed,
    BigInteger VisitArrivalTicks,
    long DepartureTicks,
    BigInteger ArrivalTicks
);

/// <summary>Owns one mathematical answer; arbitrary-witness callers compare existence, not its chosen branch.</summary>
internal sealed class JourneyOracleAnswer
{
    internal JourneyOracleAnswer(
        GraphJourneyObjective objective,
        BigInteger arrivalTicks,
        long? firstDepartureTicks,
        BigInteger totalWaitingTicks,
        JourneyOracleStep[] steps
    )
    {
        Objective = objective;
        ArrivalTicks = arrivalTicks;
        FirstDepartureTicks = firstDepartureTicks;
        TotalWaitingTicks = totalWaitingTicks;
        Steps = Array.AsReadOnly(steps);
    }

    internal GraphJourneyObjective Objective { get; }

    internal BigInteger ArrivalTicks { get; }

    internal long? FirstDepartureTicks { get; }

    internal BigInteger TotalWaitingTicks { get; }

    internal IReadOnlyList<JourneyOracleStep> Steps { get; }

    internal int HopCount => Steps.Count;

    internal BigInteger DurationTicks => FirstDepartureTicks is { } first
        ? ArrivalTicks - first
        : BigInteger.Zero;

    internal BigInteger PrimaryValue => Objective is GraphJourneyObjective.Fastest
        ? DurationTicks
        : ArrivalTicks;
}

/// <summary>Enumerates literal departures and full states without production search or arithmetic helpers.</summary>
internal static class GraphJourneyOracle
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
                            || ((edge.AvailabilityRule ?? request.EdgeAvailabilityRule)
                                is GraphEdgeAvailabilityRule.Throughout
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
                        steps[^1] = new JourneyOracleStep(
                            edge.Key,
                            node.Key,
                            neighbor.Key,
                            reversed,
                            state.FirstDeparture is null
                                ? departure
                                : state.Arrival,
                            (long)departure,
                            arrival);

                        hops[next] = nextHops;
                        pending.Enqueue(new Candidate(next, steps));
                    }
                }
            }
        }

        return winner;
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

    private static bool Covered(
        IReadOnlyList<JourneyOracleWindow>? windows,
        BigInteger start,
        BigInteger endExclusive
    )
    {
        if (windows is null)
        {
            return true;
        }

        var reached = start;

        while (reached < endExclusive)
        {
            var previous = reached;

            // WHY: Scan the indexed windows repeatedly as the independently computed coverage boundary advances.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < windows.Count; index++)
            {
                var window = windows[index];

                if (window.StartInclusive <= previous
                    && window.EndExclusive > reached)
                {
                    reached = window.EndExclusive;
                }
            }

            if (reached == previous)
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct State(
        string Node,
        BigInteger Arrival,
        long? FirstDeparture,
        BigInteger TotalWait
    );

    private sealed record Candidate(
        State State,
        JourneyOracleStep[] Steps
    );

    private sealed class StateComparer : IEqualityComparer<State>
    {
        private readonly IEqualityComparer<string> _comparer;

        public StateComparer(
            IEqualityComparer<string> comparer
        )
        {
            _comparer = comparer;
        }

        public bool Equals(
            State left,
            State right
        ) => _comparer.Equals(left.Node, right.Node)
            && left.Arrival == right.Arrival
            && left.FirstDeparture == right.FirstDeparture
            && left.TotalWait == right.TotalWait;

        public int GetHashCode(
            State value
        ) => HashCode.Combine(
            _comparer.GetHashCode(value.Node),
            value.Arrival,
            value.FirstDeparture,
            value.TotalWait);
    }
}

/// <summary>Pins the test reference against literal answers before production comparisons use it.</summary>
public sealed class GraphJourneyOracleSelfTests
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

    private static JourneyOracleEdge Edge(
        int key,
        string from,
        string to,
        long start,
        long end,
        long duration
    )
    {
        var domain = new JourneyOracleWindow(start, end);

        return new JourneyOracleEdge(key, from, to, [domain], [new JourneyOracleSection(domain, duration, 0, 1)]);
    }

    private static GraphJourneyRequest Request(
        GraphJourneyObjective objective,
        GraphJourneyStartMode start = GraphJourneyStartMode.Exact
    ) => new(Utc(0), start, GraphJourneyWaitMode.Forbidden, objective);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
