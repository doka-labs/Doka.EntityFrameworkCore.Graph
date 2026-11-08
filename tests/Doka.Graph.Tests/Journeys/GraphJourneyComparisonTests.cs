namespace Doka.Graph.Tests;

public sealed class GraphJourneyComparisonTests
{
    private readonly ITestOutputHelper _output;

    public GraphJourneyComparisonTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    [Theory]
    [InlineData(0, (int)GraphJourneyReduction.R1)]
    [InlineData(1, (int)GraphJourneyReduction.R2)]
    [InlineData(2, (int)GraphJourneyReduction.R3)]
    [InlineData(3, (int)GraphJourneyReduction.R4)]
    [InlineData(0, (int)GraphJourneyReduction.All)]
    [InlineData(1, (int)GraphJourneyReduction.All)]
    [InlineData(2, (int)GraphJourneyReduction.All)]
    [InlineData(3, (int)GraphJourneyReduction.All)]
    public async Task ActualReferenceAndReducedOwnersMatchTheOracleWithoutAUniversalWinnerThreshold(
        int control,
        int reductionValue
    )
    {
        // Arrange
        var reduction = (GraphJourneyReduction)reductionValue;
        var graph = Fixture(control);
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            control == 3
                ? GraphJourneyWaitMode.Forbidden
                : GraphJourneyWaitMode.Allowed,
            control is 0 or 3
                ? GraphJourneyObjective.Fastest
                : GraphJourneyObjective.EarliestArrival,
            maximumTotalWait: control == 0
                ? TimeSpan.FromTicks(4)
                : null,
            latestFirstDeparture: Utc(5));

        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var referenceIo = new GraphJourneyFootprintFixtures.Recorder();
        var reducedIo = new GraphJourneyFootprintFixtures.Recorder();
        var unobservedIo = new GraphJourneyFootprintFixtures.Recorder();
        var reference = Source(graph, control, referenceIo);
        var reduced = Source(graph, control, reducedIo);
        var unobserved = Source(graph, control, unobservedIo);
        var referenceCounters = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var reducedCounters = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var unobservedCounters = new GraphJourneyDiagnostics();
        var input = Input(graph, control);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 1_000_000,
            MaxRetainedSearchStates = 100_000,
        };

        // Act
        var first = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(reference, referenceIo),
            reductions: GraphJourneyReduction.None,
            diagnostics: referenceCounters).ExecuteAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var second = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(reduced, reducedIo),
            reductions: reduction,
            diagnostics: reducedCounters).ExecuteAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var plain = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(unobserved, unobservedIo),
            reductions: GraphJourneyReduction.All,
            diagnostics: unobservedCounters).ExecuteAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var referenceReport = referenceIo.Capture();
        var reducedReport = reducedIo.Capture();
        var plainReport = unobservedIo.Capture();

        // Assert
        Write(
            "observed-reference-None",
            control,
            reference,
            referenceCounters,
            referenceReport,
            input,
            new
            {
                outcome = first.Outcome.ToString(),
                first.IsOptimal,
                witness = GraphJourneyFootprintTests.WitnessData(first.Journey),
            });

        Write(
            "observed-" + reduction,
            control,
            reduced,
            reducedCounters,
            reducedReport,
            input,
            new
            {
                outcome = second.Outcome.ToString(),
                second.IsOptimal,
                witness = GraphJourneyFootprintTests.WitnessData(second.Journey),
            });

        Write(
            "unobserved-All",
            control,
            unobserved,
            unobservedCounters,
            plainReport,
            input,
            new
            {
                outcome = plain.Outcome.ToString(),
                plain.IsOptimal,
                witness = GraphJourneyFootprintTests.WitnessData(plain.Journey),
            });

        AssertObserved(reference, referenceCounters, referenceReport, GraphJourneyFootprintFixtures.Mode.ObservedNone);
        AssertObserved(reduced, reducedCounters, reducedReport, GraphJourneyFootprintFixtures.Mode.ObservedAll);
        AssertObserved(unobserved, unobservedCounters, plainReport, GraphJourneyFootprintFixtures.Mode.UnobservedAll);
        Assert.NotNull(expected);
        Assert.NotNull(first.Journey);
        Assert.NotNull(second.Journey);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, first.Journey);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, second.Journey);
        Assert.Equal(0, reference.LastExecution!.RetainedRecords);
        Assert.Equal(0, reduced.LastExecution!.RetainedRecords);
        Assert.Equal(0, reference.LiveJourneyCursors);
        Assert.Equal(0, reduced.LiveJourneyCursors);
        Assert.NotNull(plain.Journey);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, plain.Journey);
        Assert.Equal(0, unobserved.LastExecution!.RetainedRecords);
        Assert.Equal(0, unobserved.LiveJourneyCursors);
        if (request.Objective is GraphJourneyObjective.Fastest)
        {
            Assert.Equal(second.Journey.Duration, plain.Journey.Duration);
        }
        else
        {
            Assert.Equal(second.Journey.ArrivalUtc, plain.Journey.ArrivalUtc);
        }

        Assert.Equal(second.Journey.Count, plain.Journey.Count);
        Assert.Null(unobservedCounters.Observations);
    }

    [Fact]
    public async Task CertifiedCycleClosureIsAProofWhileABudgetStoppedReferenceRemainsUnknown()
    {
        // Arrange
        var first = CyclicSource();
        var second = CyclicSource();
        var third = CyclicSource();
        var firstIo = new GraphJourneyFootprintFixtures.Recorder();
        var secondIo = new GraphJourneyFootprintFixtures.Recorder();
        var thirdIo = new GraphJourneyFootprintFixtures.Recorder();
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival);

        var referenceCounters = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var reducedCounters = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var unobservedCounters = new GraphJourneyDiagnostics();
        var input = new
        {
            nodes = 3,
            edges = 2,
            constantDurationEdges = 2,
            unboundedNodeAndEdgeAvailability = true,
            selfLoop = true,
            firstDurationTicks = 0,
            loopDurationTicks = 1,
            proofContrast = "Bounded None stays unknown; certified reduced modes prove NoRoute. "
                + "These counts describe different proof completion, not equal completed proofs.",
        };

        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 12,
            MaxRetainedSearchStates = 1024,
        };

        // Act
        var reference = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(first, firstIo),
            reductions: GraphJourneyReduction.None,
            diagnostics: referenceCounters).ExploreAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var reduced = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(second, secondIo),
            reductions: GraphJourneyReduction.R4,
            diagnostics: reducedCounters).ExecuteAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var plain = await new GraphJourneyTraversal<string, string, int>(
            new GraphJourneyFootprintFixtures.RecordingSource(third, thirdIo),
            reductions: GraphJourneyReduction.All,
            diagnostics: unobservedCounters).ExecuteAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        var referenceReport = firstIo.Capture();
        var reducedReport = secondIo.Capture();
        var plainReport = thirdIo.Capture();

        // Assert
        Write(
            "observed-bounded-reference",
            4,
            first,
            referenceCounters,
            referenceReport,
            input,
            new
            {
                reference.IsComplete,
                stop = reference.StopReason.ToString(),
                result = reference.Result?.Outcome.ToString(),
                incumbent = GraphJourneyFootprintTests.WitnessData(reference.Incumbent),
            });

        Write(
            "observed-certified-R4",
            4,
            second,
            reducedCounters,
            reducedReport,
            input,
            new
            {
                outcome = reduced.Outcome.ToString(),
                reduced.IsOptimal,
            });

        Write(
            "unobserved-certified-All",
            4,
            third,
            unobservedCounters,
            plainReport,
            input,
            new
            {
                outcome = plain.Outcome.ToString(),
                plain.IsOptimal,
            });

        AssertObserved(first, referenceCounters, referenceReport, GraphJourneyFootprintFixtures.Mode.ObservedNone);
        AssertObserved(second, reducedCounters, reducedReport, GraphJourneyFootprintFixtures.Mode.ObservedAll);
        AssertObserved(third, unobservedCounters, plainReport, GraphJourneyFootprintFixtures.Mode.UnobservedAll);
        Assert.False(reference.IsComplete);
        Assert.Null(reference.Result);
        Assert.Null(reference.Incumbent);
        Assert.Equal(GraphStopReason.TransitionLimit, reference.StopReason);
        Assert.Equal(GraphJourneyOutcome.NoRoute, reduced.Outcome);
        Assert.True(reducedCounters.TranslationUsed);
        Assert.Equal(0, first.LastExecution!.RetainedRecords);
        Assert.Equal(0, second.LastExecution!.RetainedRecords);
        Assert.Equal(GraphJourneyOutcome.NoRoute, plain.Outcome);
        Assert.True(unobservedCounters.TranslationUsed);
        Assert.Null(unobservedCounters.Observations);
        Assert.Equal(0, third.LastExecution!.RetainedRecords);
        Assert.Equal(0, third.LiveJourneyCursors);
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

    private static GraphJourneyReadSourceFixture<string> CyclicSource()
        => new(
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
    )
        => control switch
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
    )
        => new(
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
