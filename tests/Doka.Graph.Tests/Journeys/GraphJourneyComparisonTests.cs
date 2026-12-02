namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyComparisonTests
{
    private readonly ITestOutputHelper _output;

    public GraphJourneyComparisonTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    private void Write(
        string mode,
        int control,
        GraphJourneyReadSourceFixture<string> source,
        GraphJourneyDiagnostics values,
        GraphJourneyFootprintFixtures.RecorderReport recorder,
        object input,
        object outcome
    ) => GraphJourneyFootprintTests.Write(
        _output,
        new GraphJourneyFootprintTests.Report(
            "original-" + control.ToString(CultureInfo.InvariantCulture),
            mode,
            "actual-query",
            input,
            values,
            recorder,
            source.LastExecution?.RetainedRecords,
            source.LastExecution?.ExaminedTransitions,
            source.LastExecution?.PeakRetainedRecords,
            outcome));

    private static void AssertObserved(
        GraphJourneyReadSourceFixture<string> actualSource,
        GraphJourneyDiagnostics diagnostics,
        GraphJourneyFootprintFixtures.RecorderReport report,
        GraphJourneyFootprintFixtures.Mode mode
    )
    {
        Assert.Equal(0, actualSource.LastExecution!.RetainedRecords);
        Assert.Equal(0, actualSource.LiveJourneyCursors);
        Assert.True(report.IsValid);
        Assert.Equal(0, report.DroppedCalls);

        foreach (var source in report.Sources)
        {
            Assert.Equal(0, source.LiveCursors);
        }

        GraphJourneyFootprintFixtures.AssertLedger(mode, diagnostics.Snapshot);
    }

    private static GraphJourneyReadSourceFixture<string> CyclicSource() => new(
        [Node("S"), Node("V"), Node("T")],
        [
            new JourneyTestEdge<string>(11, "S", "V", TimeSpan.Zero),
            new JourneyTestEdge<string>(12, "V", "V", TimeSpan.FromTicks(1)),
        ],
        new GraphRules(GraphKind.Directed, allowSelfLoops: true)) { BatchSize = 4 };

    /// <summary>Copies literal declarations into the same source shapes with transparent demand recorders.</summary>
    private static GraphJourneyReadSourceFixture<string> Source(
        JourneyOracleGraph graph,
        int control,
        GraphJourneyFootprintFixtures.Recorder recorder
    )
    {
        if (control == 3)
        {
            // WHY: Preserve the source-certified unbounded definition and its independently bounded oracle counterpart.
            return new GraphJourneyReadSourceFixture<string>(
                [Node("S"), Node("V"), Node("T")],
                [
                    new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromTicks(1)),
                    new JourneyTestEdge<string>(12, "V", "T", TimeSpan.FromTicks(1)),
                ])
            {
                BatchSize = 4,
            };
        }

        var nodes = new GraphJourneyNodeFacts<string>[graph.Nodes.Count];

        for (var index = 0; index < nodes.Length; index++)
        {
            var node = graph.Nodes[index];
            var availability = Literal(node.Availability);
            nodes[index] = GraphJourneyReadSourceFixture<string>.Node(
                node.Key,
                availability is null
                    ? null
                    : GraphJourneyFootprintFixtures.Availability(
                        recorder,
                        GraphJourneyFootprintFixtures.SourceKind.NodeAvailability,
                        0,
                        availability,
                        node.Key),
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
            var rows = new GraphDurationContribution[edge.Sections.Count];

            for (var offset = 0; offset < rows.Length; offset++)
            {
                var section = edge.Sections[offset];
                rows[offset] = new GraphDurationContribution(
                    new GraphJourneyTemporalRange(section.Domain.StartInclusive, section.Domain.EndExclusive),
                    new GraphDurationFunction(
                        checked((Int128)section.Intercept),
                        checked((long)section.Slope),
                        section.Denominator),
                    BigInteger.Zero);
            }

            edges[index] = new JourneyTestEdge<string>(
                edge.Key,
                edge.Source,
                edge.Target,
                DurationSource: GraphJourneyFootprintFixtures.Durations(
                    recorder,
                    edge.Key,
                    new JourneyLiteralDurations(rows)),
                Availability: GraphJourneyFootprintFixtures.Availability(
                    recorder,
                    GraphJourneyFootprintFixtures.SourceKind.EdgeAvailability,
                    edge.Key,
                    Literal(edge.Availability)!),
                AvailabilityRule: edge.AvailabilityRule,
                Kind: edge.Kind,
                IsAdmitted: edge.IsAdmitted);
        }

        return new GraphJourneyReadSourceFixture<string>(
            nodes,
            edges,
            new GraphRules(graph.Kind, graph.AllowSelfLoops, graph.IsMultigraph),
            graph.NodeComparer)
        {
            BatchSize = 4,
        };
    }

    private static JourneyLiteralAvailability? Literal(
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

    private static object Input(
        JourneyOracleGraph graph,
        int control
    )
    {
        var windows = 0;
        var sections = 0;

        // WHY: Accumulate node-window counts directly from the indexed oracle graph.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < graph.Nodes.Count; index++)
        {
            windows += graph.Nodes[index].Availability?.Count ?? 0;
        }

        // WHY: Read each indexed edge once while accumulating both window and section counts.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < graph.Edges.Count; index++)
        {
            windows += graph.Edges[index].Availability.Count;
            sections += graph.Edges[index].Sections.Count;
        }

        return new
        {
            actual = control == 3
                ? new GraphJourneyFootprintFixtures.InputSizes(3, 2)
                : new GraphJourneyFootprintFixtures.InputSizes(
                    graph.Nodes.Count,
                    graph.Edges.Count,
                    RawDurationRows: sections,
                    LiteralAvailabilityRows: windows),
            actualDefinition = control == 3
                ? "unbounded constant-duration complete relation"
                : "finite literal inputs",
            constantDurationEdges = control == 3
                ? 2
                : 0,
            oracleCounterpart = new
            {
                nodes = graph.Nodes.Count,
                edges = graph.Edges.Count,
                windows,
                sections,
            },
            counterpartNote = control == 3
                ? "D<=5 and two duration-one edges make the finite[0,8) oracle counterpart complete."
                : "Oracle and source use the same literal declaration; expectations never use source arithmetic.",
        };
    }

    private static JourneyOracleGraph Fixture(
        int control
    ) => control switch
    {
        0 => new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode("X"), new JourneyOracleNode("Y"),
                new JourneyOracleNode("V"), new JourneyOracleNode("T"),
            ],
            [
                Constant(11, "S", "X", 1, 5, 6), Constant(12, "X", "V", 0, 10, 11),
                Constant(13, "S", "Y", 5, 0, 1), Constant(14, "Y", "V", 5, 5, 6),
                Constant(15, "V", "T", 0, 11, 12),
            ]),
        1 => new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("V"), new JourneyOracleNode("T")],
            [
                Constant(11, "S", "V", 1, 0, 1), Constant(12, "S", "V", 2, 0, 1),
                Constant(13, "V", "T", 1, 5, 6),
            ]),
        2 => new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode("V"), new JourneyOracleNode("U"),
                new JourneyOracleNode("T"),
            ],
            [
                Constant(11, "S", "V", 0, 0, 1),
                new JourneyOracleEdge(
                    12,
                    "V",
                    "U",
                    [new JourneyOracleWindow(0, 6)],
                    [new JourneyOracleSection(new JourneyOracleWindow(0, 6), 10, -1, 1)]),
                Constant(13, "U", "T", 0, 11, 12),
            ]),

        // WHY: D<=5, NoWait and exactly two duration-one edges make [0,8) a complete literal counterpart.
        3 => new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("V"), new JourneyOracleNode("T")],
            [Constant(11, "S", "V", 1, 0, 8), Constant(12, "V", "T", 1, 0, 8)]),
        _ => throw new ArgumentOutOfRangeException(nameof(control)),
    };

    private static JourneyOracleEdge Constant(
        int key,
        string from,
        string to,
        long duration,
        long first,
        long end
    ) => new(
        key,
        from,
        to,
        [new JourneyOracleWindow(first, end)],
        [new JourneyOracleSection(new JourneyOracleWindow(first, end), duration, 0, 1)]);

    private static GraphJourneyNodeFacts<string> Node(
        string key
    ) => GraphJourneyReadSourceFixture<string>.Node(key);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
