namespace Doka.Graph.Tests;

/// <summary>Exercises actual journey owners and failures with explicitly requested operation observations.</summary>
public sealed partial class GraphJourneyObservationTests
{
    private readonly ITestOutputHelper _output;

    public GraphJourneyObservationTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    private static GraphJourneyDiagnostics Observed() => new() { Observations = new GraphExecutionObservations() };

    private static GraphQueryOptions Measured(
        long transitions = 1000,
        long retained = 4096
    ) => new()
    {
        MaxExaminedTransitions = transitions,
        MaxRetainedSearchStates = retained,
    };

    private static GraphJourneyRequest Exact(
        GraphJourneyObjective objective = GraphJourneyObjective.EarliestArrival
    ) => new(Utc(0), GraphJourneyStartMode.Exact, GraphJourneyWaitMode.Forbidden, objective);

    private static GraphJourneyTraversal<string, string, int> Traversal(
        GraphJourneyReadSourceFixture<string> source,
        GraphJourneyDiagnostics diagnostics,
        TimeProvider? clock = null,
        GraphJourneyReduction reductions = GraphJourneyReduction.All
    ) => new(source, timeProvider: clock, reductions: reductions, diagnostics: diagnostics);

    private static GraphJourneyNodeFacts<string> Node(
        string key,
        IGraphJourneyAvailabilitySource? availability = null
    ) => GraphJourneyReadSourceFixture<string>.Node(key, availability);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private static GraphJourneyReadSourceFixture<string> TwoHop(
        IGraphJourneyAvailabilitySource? middle = null
    ) => new(
        [Node("S"), Node("V", middle), Node("T")],
        [
            new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromTicks(1)),
            new JourneyTestEdge<string>(12, "V", "T", TimeSpan.FromTicks(1)),
        ]);

    private static JourneyOracleGraph TwoHopLiteral() => new(
        [
            new JourneyOracleNode("S"), new JourneyOracleNode("V", [new JourneyOracleWindow(0, 10)]),
            new JourneyOracleNode("T"),
        ],
        [LiteralEdge(11, "S", "V", 0, 1), LiteralEdge(12, "V", "T", 1, 2)]);

    private static JourneyOracleEdge LiteralEdge(
        int key,
        string from,
        string to,
        long departure,
        long arrival
    ) => new(
        key,
        from,
        to,
        [new JourneyOracleWindow(departure, departure + 1)],
        [new JourneyOracleSection(new JourneyOracleWindow(departure, departure + 1), arrival - departure, 0, 1)]);

    private static void AssertTwoHopResult(
        GraphJourneyResult<string, string, int> result,
        GraphJourneyObjective objective
    )
    {
        Assert.Equal(objective, result.Objective);
        Assert.True(result.Exists);
        Assert.Equal(
            objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest,
            result.IsOptimal);

        if (objective is GraphJourneyObjective.Existence)
        {
            Assert.Null(result.Journey);

            return;
        }

        var journey = Assert.IsType<GraphJourney<string, string, int>>(result.Journey);
        Assert.Equal(2, journey.Count);
        Assert.Equal("S", journey.Start.Key);
        Assert.Equal("T", journey.End.Key);
        Assert.Equal(0, journey.FirstDepartureUtc?.Ticks);
        Assert.Equal(2, journey.ArrivalUtc.Ticks);
        Assert.Equal(2, journey.Duration.Ticks);
        Assert.Equal(0, journey.InitialDelay.Ticks);
        Assert.Equal(0, journey.TotalWaiting.Ticks);
        Assert.Equal(11, journey[0].Edge.Key);
        Assert.Equal(12, journey[1].Edge.Key);
        Assert.Equal(0, journey[0].DepartureUtc.Ticks);
        Assert.Equal(1, journey[0].ArrivalUtc.Ticks);
        Assert.Equal(1, journey[1].DepartureUtc.Ticks);
        Assert.Equal(2, journey[1].ArrivalUtc.Ticks);
    }

    private GraphExecutionObservations.Snapshot AssertClosed(
        GraphJourneyReadSourceFixture<string> source,
        GraphJourneyDiagnostics diagnostics
    )
    {
        var final = Assert.IsType<GraphExecutionObservations.Snapshot>(diagnostics.Snapshot);
        var execution = Assert.IsType<GraphExecutionScope>(source.LastExecution);
        Write("whole query", final, execution);
        GraphDurationSourceObservationTests.AssertClosed(final, execution);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(execution.PeakRetainedRecords, final.ObservedPeak);

        return final;
    }

    private void Write(
        string point,
        GraphExecutionObservations.Snapshot final,
        GraphExecutionScope execution
    ) => _output.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                point,
                final.IsValid,
                final.Invalidity,
                final.ObservedRetained,
                final.ObservedPeak,
                final.Acquired,
                final.Released,
                final.RecordingOperations,
                final.CapturedSnapshots,
                final.PeakRoleCellsCopied,
                final.SnapshotEntriesCopied,
                execution.ExaminedTransitions,
                note =
                    "Logical global peak uses simultaneous roles; capacities are slots "
                    + "and numeric widths are encoding. "
                    + "Clock snapshot reads are test observation work; "
                    + "no CPU or physical-byte threshold is asserted.",
            }));

    private static GraphJourneyReadSourceFixture<string> Chain(
        int edges
    )
    {
        var nodes = new GraphJourneyNodeFacts<string>[edges + 1];
        var originals = new JourneyTestEdge<string>[edges];

        for (var index = 0; index < nodes.Length; index++)
        {
            nodes[index] = Node("N" + index.ToString(CultureInfo.InvariantCulture));
        }

        for (var index = 0; index < originals.Length; index++)
        {
            originals[index] = new JourneyTestEdge<string>(
                1000 + index,
                nodes[index].Inspection.CanonicalKey,
                nodes[index + 1].Inspection.CanonicalKey,
                TimeSpan.FromTicks(1));
        }

        return new GraphJourneyReadSourceFixture<string>(nodes, originals);
    }

    private static AvailabilityRecorder ScanTarget()
    {
        var windows = new GraphJourneyTemporalRange[512];

        for (var index = 0; index < windows.Length; index++)
        {
            windows[index] = new GraphJourneyTemporalRange(4 * index + 1, 4 * index + 2);
        }

        return new AvailabilityRecorder(new JourneyLiteralAvailability(windows));
    }

    private static GraphJourneyReadSourceFixture<string> ScanSource(
        AvailabilityRecorder target
    ) => new([Node("S"), Node("T", target)], [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

    private static GraphJourneyRequest ScanRequest() => new(
        Utc(0),
        GraphJourneyStartMode.AtOrAfter,
        GraphJourneyWaitMode.Allowed,
        GraphJourneyObjective.EarliestArrival,
        latestFirstDeparture: Utc(2047),
        latestArrival: Utc(2048));

    private static void AssertScanStoppedInsideFirstBatch(
        GraphJourneyReadSourceFixture<string> source,
        AvailabilityRecorder target,
        ScanClock clock,
        GraphExecutionObservations.Snapshot final
    )
    {
        Assert.True(clock.Armed);
        Assert.True(clock.Triggered);
        Assert.Equal(16, clock.InspectionsAtTrigger);
        Assert.Equal(1, target.ReadCalls);
        Assert.Equal(128, target.RowsReturned);
        Assert.False(target.LastCoverage.IsComplete);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.InRange(final.Work(GraphObservationMetric.AvailabilityWindowsScanned) - clock.BaselineScans, 16, 127);
        Assert.Equal(128, final.Work(GraphObservationMetric.AvailabilityRowsCopied));
        Assert.Equal(0, final.Work(GraphObservationMetric.OutputStepsConstructed));
    }

    /// <summary>Derives each component label from its real predecessor and the declared literal edge.</summary>
    private static int AddLiteral(
        GraphJourneyStateStore<string, int> state,
        int parent,
        string node,
        int edgeKey,
        long departure,
        long arrival
    )
    {
        var edge = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                node,
                edgeKey,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node(node),
            TimeSpan.FromTicks(arrival - departure));

        long first;
        long waiting;
        long hops;

        {
            ref readonly var prefix = ref state.Borrow(parent);
            first = prefix.IsInitial
                ? departure
                : prefix.FirstDeparture;

            waiting = prefix.IsInitial
                ? 0
                : prefix.TotalWait + departure - prefix.Arrival;

            hops = prefix.Hops + 1;
        }

        var result = state.TryAdd(
            parent,
            in edge,
            departure,
            arrival,
            first,
            waiting,
            hops,
            default);

        if (result < 0)
        {
            throw new InvalidOperationException("The declared genuine component history was rejected.");
        }

        return result;
    }

    private static GraphBudgetExceededException DeniedForeignAcquisition(
        GraphExecutionScope earlier
    )
    {
        try
        {
            earlier.Retain(1, GraphRetainedRole.SourceCursor);
        }
        catch (GraphBudgetExceededException failure)
        {
            return failure;
        }

        throw new InvalidOperationException("A zero-capacity foreign scope accepted an actual cursor reservation.");
    }

    /// <summary>Counts comparer use so a synchronous subset observation cannot hide semantic lookups.</summary>
    private sealed class CountingComparer : IEqualityComparer<string>
    {
        internal int Calls { get; private set; }

        /// <inheritdoc />
        public bool Equals(
            string? x,
            string? y
        )
        {
            Calls++;

            return StringComparer.Ordinal.Equals(x, y);
        }

        /// <inheritdoc />
        public int GetHashCode(
            string value
        )
        {
            Calls++;

            return StringComparer.Ordinal.GetHashCode(value);
        }
    }

    /// <summary>Uses declared timestamps and test-local observation without a wall-clock timing condition.</summary>
    private sealed class ControlledClock : TimeProvider
    {
        internal long Ticks { get; set; }
        internal Func<long>? Observe { get; init; }

        /// <inheritdoc />
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <inheritdoc />
        public override long GetTimestamp() => Observe?.Invoke() ?? Ticks;
    }
}
