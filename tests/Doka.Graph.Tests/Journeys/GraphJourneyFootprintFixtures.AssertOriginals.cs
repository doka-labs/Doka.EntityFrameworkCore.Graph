namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
{
    /// <summary>Checks raw original identity and visit arithmetic after every operation owner has ended.</summary>
    private static void AssertOriginals(
        Scene scene,
        GraphJourney<string, string, int> journey,
        string start,
        string target
    )
    {
        Assert.Equal(start, journey.Start.Key);
        Assert.Equal(target, journey.End.Key);
        Assert.Equal(scene.Request.ReferenceTimeUtc, journey.ReferenceTimeUtc);
        long totalWait = 0;
        var previousNode = start;
        long? previousArrival = null;

        // WHY: Validate each indexed journey step against the previous canonical node and arrival.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < journey.Count; index++)
        {
            var step = journey[index];
            Assert.True(scene.Originals.TryGetValue(step.Edge.Key, out var original));
            Assert.Equal(previousNode, original.From);
            Assert.Equal(original.From, step.From.Key);
            Assert.Equal(original.To, step.To.Key);
            Assert.Equal(original.From, step.Edge.Source);
            Assert.Equal(original.To, step.Edge.Target);
            Assert.Equal(EdgeKind.Directed, step.Edge.Kind);
            Assert.Equal(scene.Source.Graph, step.Edge.Graph);
            Assert.False(step.IsReversed);
            Assert.Equal(scene.Source.Graph, step.From.Graph);
            Assert.Equal(scene.Source.Graph, step.To.Graph);
            Assert.Equal(previousArrival ?? step.DepartureUtc.Ticks, step.VisitArrivalUtc.Ticks);
            Assert.True(step.DepartureUtc.Ticks >= step.VisitArrivalUtc.Ticks);
            Assert.True(step.ArrivalUtc.Ticks >= step.DepartureUtc.Ticks);
            totalWait = checked(totalWait + step.DepartureUtc.Ticks - step.VisitArrivalUtc.Ticks);
            previousNode = original.To;
            previousArrival = step.ArrivalUtc.Ticks;
        }

        Assert.Equal(totalWait, journey.TotalWaiting.Ticks);
    }

    internal static void AssertLedger(
        Mode mode,
        GraphExecutionObservations.Snapshot? snapshot
    )
    {
        if (mode is Mode.UnobservedAll)
        {
            Assert.Null(snapshot);

            return;
        }

        Assert.NotNull(snapshot);
        GraphExecutionObservationsTests.AssertLedger(snapshot, 0, snapshot.ObservedPeak);
        Assert.Equal(
            0,
            snapshot.Role(GraphRetainedRole.Unclassified)
                .Acquired);

        foreach (var capacity in snapshot.Capacities)
        {
            Assert.Equal(0, capacity.Current);
        }
    }

    private static GraphJourneyDiagnostics CreateDiagnostics(
        Mode mode
    ) => new()
    {
        Observations = mode is Mode.UnobservedAll
            ? null
            : new GraphExecutionObservations(),
    };

    private static GraphJourneyReduction Reduction(
        Mode mode
    ) => mode is Mode.ObservedNone
        ? GraphJourneyReduction.None
        : GraphJourneyReduction.All;

    private static JourneyTestEdge<string> Constant(
        Recorder recorder,
        int key,
        string from,
        string to,
        long start,
        long end,
        long duration
    ) => new(
        key,
        from,
        to,
        TimeSpan.FromTicks(duration),
        Availability: Availability(
            recorder,
            SourceKind.EdgeAvailability,
            key,
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(start, end)])));

    /// <summary>Wraps an actual temporal input, also used by the existing comparison source builder.</summary>
    internal static IGraphJourneyAvailabilitySource Availability(
        Recorder recorder,
        SourceKind kind,
        int edge,
        IGraphJourneyAvailabilitySource source,
        string node = ""
    ) => new RecordingAvailability(source, recorder, new Address(kind, node, edge));

    /// <summary>Preserves the actual duration producer and the consumer's requested batch maxima.</summary>
    internal static IGraphDurationContributionSource Durations(
        Recorder recorder,
        int edge,
        IGraphDurationContributionSource source
    ) => new RecordingDurations(source, recorder, new Address(SourceKind.Duration, "", edge));

    private static GraphJourneyNodeFacts<string> CreateNode(
        string key
    ) => GraphJourneyReadSourceFixture<string>.Node(key);

    private static string Layer(
        int layer,
        int column
    ) => "L" + layer.ToString(CultureInfo.InvariantCulture) + ":" + column.ToString(CultureInfo.InvariantCulture);

    private static string A(
        int index
    ) => "A" + index.ToString(CultureInfo.InvariantCulture);

    private static string X(
        int index
    ) => "X" + index.ToString(CultureInfo.InvariantCulture);

    private static string B(
        int index
    ) => "B" + index.ToString(CultureInfo.InvariantCulture);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    /// <summary>Independent integer ceiling for the finite positive FP04 raw numerator.</summary>
    private static long Ceiling(
        long numerator,
        long denominator
    ) => numerator / denominator
        + (numerator % denominator == 0
            ? 0
            : 1);

    internal enum Family
    {
        LayeredDag,
        DiamondHistory,
        NoWaitAntichain,
        UtcPhase,
        CalendarPartners,
        WideRaw,
        CertifiedNativeEnd,
        UnknownTail,
        Failure,
    }

    internal enum Mode
    {
        ObservedNone,
        ObservedAll,
        UnobservedAll,
    }

    internal enum FailureCase
    {
        Read,
        ReadAndCleanup,
        Cancellation,
        TransitionBudget,
    }

    // WHY: System.Text.Json reads these properties for the footprint report.
    /// <summary>Separates immutable pre-query declarations from observed query copies and preparation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    internal readonly record struct InputSizes(
        int Nodes,
        int Edges,
        int PeriodicRules = 0,
        int CalendarRules = 0,
        long? OccurrencesPerRule = null,
        int TemplateSections = 0,
        int RawCuts = 0,
        int ZoneSnapshots = 0,
        int ZoneRules = 0,
        int ZoneOffsets = 0,
        int RawDurationRows = 0,
        int LiteralAvailabilityRows = 0
    );

    /// <summary>Stores only declared original identity; the validator derives each family's literal timing.</summary>
    internal readonly record struct Original(
        int Key,
        string From,
        string To
    );

    /// <summary>Owns fixture instrumentation; disposal closes its optional test cancellation source.</summary>
    internal sealed class Scene : IDisposable
    {
        internal Scene(
            Family family,
            GraphJourneyNodeFacts<string>[] nodes,
            JourneyTestEdge<string>[] edges,
            GraphJourneyRequest request,
            InputSizes input,
            Recorder recorder,
            FailureControl? failure = null
        )
        {
            Family = family;
            Request = request;
            Input = input;
            Recorder = recorder;
            Failure = failure;
            Originals = new Dictionary<int, Original>(edges.Length);

            foreach (var edge in edges)
            {
                Originals.Add(edge.Key, new Original(edge.Key, edge.Source, edge.Target));
            }

            Source = new RecordingSource(
                new GraphJourneyReadSourceFixture<string>(nodes, edges)
                {
                    BatchSize = 4,
                },
                recorder);
        }

        internal Family Family { get; }
        internal GraphJourneyRequest Request { get; }
        internal InputSizes Input { get; }
        internal Dictionary<int, Original> Originals { get; }
        internal RecordingSource Source { get; }
        internal Recorder Recorder { get; }
        internal FailureControl? Failure { get; }

        /// <summary>Only the failure-budget variant changes the common cardinal bounds.</summary>
        internal GraphQueryOptions Options => new()
        {
            MaxExaminedTransitions = Failure?.Case is FailureCase.TransitionBudget
                ? 1
                : 1_000_000,
            MaxRetainedSearchStates = 100_000,
        };

        public void Dispose() => Failure?.Dispose();
    }

    /// <summary>Retains authentic errors for identity checks; reports are separate data copies.</summary>
    internal sealed record TerminalRun(
        Mode Mode,
        GraphJourneyResult<string, string, int>? Result,
        GraphJourneyExploration<string, string, int>? Exploration,
        Exception? Error,
        GraphJourneyDiagnostics Diagnostics,
        RecorderReport Io,
        long? FinalRetained,
        long? Examined,
        int LiveEdgeCursors,
        int Inspections
    );

    /// <summary>Reports real component lifetime, explicitly without a terminal optimum claim or source I/O.</summary>
    internal sealed record OwnerRun(
        Mode Mode,
        GraphJourney<string, string, int> Journey,
        GraphJourneyOwnershipSubset BeforeOutputOwnership,
        GraphExecutionObservations.Snapshot? BeforeOutput,
        GraphExecutionObservations.Snapshot? WithOutput,
        GraphExecutionObservations.Snapshot? Final,
        GraphJourneyDiagnostics Diagnostics,
        long? FinalRetained
    );

    private sealed class HeldReplacementWork : GraphJourneyWork<string, int>
    {
        public HeldReplacementWork(
            GraphExecutionScope execution,
            GraphJourneyStateStore<string, int> state,
            int parent
        )
            : base(
                execution,
                state,
                parent,
                new GraphJourneyPriority(
                    state.Borrow(parent)
                        .Arrival,
                    state.Borrow(parent)
                        .Hops),
                GraphRetainedRole.StateWork) { }
    }

    internal enum SourceKind
    {
        Edges,
        NodeAvailability,
        EdgeAvailability,
        Duration,
        Cuts,
        Count,
    }

    internal enum CallStage
    {
        Open,
        Read,
        Cleanup,
    }

    internal enum CallStatus
    {
        Pending,
        Success,
        Eof,
        Failure,
    }

    /// <summary>Identifies a literal test input, never a provider connection or production registry.</summary>
    internal readonly record struct Address(
        SourceKind Kind,
        string Node,
        int Edge
    );

    /// <summary>Records one actual call and complete demand; delegated maximum0 means no read was delegated.</summary>
    internal readonly record struct Call(
        Address Source,
        long Cursor,
        CallStage Stage,
        GraphTickRange? Demand,
        GraphTraversalDirection? Direction,
        int RequestedMaximum,
        int DelegatedMaximum,
        int ReturnedRows,
        CallStatus Status
    );

    internal readonly record struct SourceCounts(
        SourceKind Kind,
        long Opens,
        long Reads,
        long Eofs,
        long Rows,
        long Cleanups,
        long LiveCursors,
        long OpenFailures,
        long ReadFailures,
        long CleanupFailures
    );

    // WHY: System.Text.Json reads these properties for the footprint report.
    /// <summary>Labels test-only demand analysis and scratch separately from production collector costs.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    internal readonly record struct DemandSummary(
        long RepeatedDemands,
        long OverlappingPairs,
        int CallsInspected,
        int TemporalOpenRangesSorted,
        int Groups,
        int MaximumEndpointCapacity
    );

    /// <summary>Owns copied I/O data; arrays contain no scope, cursor, source or exception reference.</summary>
    internal sealed class RecorderReport
    {
        private readonly Call[] _calls;
        private readonly SourceCounts[] _sources;

        internal RecorderReport(
            bool valid,
            long dropped,
            Call[] calls,
            SourceCounts[] sources,
            int capacity,
            long completionUpdates,
            long captureEntriesCopied,
            DemandSummary summary
        )
        {
            IsValid = valid;
            DroppedCalls = dropped;
            _calls = calls;
            _sources = sources;
            LogCapacitySlots = capacity;
            CompletionUpdates = completionUpdates;
            CaptureEntriesCopied = captureEntriesCopied;
            Demands = summary;
        }

        internal bool IsValid { get; }
        internal long DroppedCalls { get; }
        internal ReadOnlySpan<Call> Calls => _calls;
        internal ReadOnlySpan<SourceCounts> Sources => _sources;
        internal int LogCapacitySlots { get; }
        internal long CompletionUpdates { get; }
        internal long CaptureEntriesCopied { get; }
        internal DemandSummary Demands { get; }
    }
}
