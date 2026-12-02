namespace Doka.Graph.Tests;

/// <summary>Checks exact immediate-continuation pruning independently of tick-domain size.</summary>
public sealed partial class GraphJourneyContinuationTests
{
    private const long Second = TimeSpan.TicksPerSecond;

    private static readonly GraphQueryOptions s_bounded = new()
    {
        MaxExaminedTransitions = 96,
        MaxRetainedSearchStates = long.MaxValue,
    };

    private static GraphJourneyTraversal<string, string, int> Engine(
        GraphJourneyReadSourceFixture<string> source,
        GraphJourneyReduction reductions = GraphJourneyReduction.R5
    ) => new(source, reductions: reductions);

    private static GraphJourneyReadSourceFixture<string> Source(
        JourneyTestEdge<string>[] edges
    ) => new([Node("S"), Node("V"), Node("T")], edges);

    private static GraphJourneyNodeFacts<string> Node(
        string key,
        IGraphJourneyAvailabilitySource? availability = null
    ) => GraphJourneyReadSourceFixture<string>.Node(key, availability);

    private static JourneyTestEdge<string> Profile(
        int key,
        string source,
        string target,
        long end,
        long duration,
        long change
    ) => new(
        key,
        source,
        target,
        DurationSource: new GraphDurationProfileSource(
            GraphDurationProfile.Create(
            [
                new GraphDurationSection.Affine(
                    new GraphTimeWindow(Utc(0), Utc(end)),
                    TimeSpan.FromTicks(duration),
                    Utc(0),
                    change,
                    1),
            ])));

    private static JourneyLiteralAvailability Windows(
        long first,
        long end
    ) => new([new GraphJourneyTemporalRange(first, end)]);

    private static GraphJourneyRequest Request(
        GraphJourneyObjective objective,
        long latestDeparture,
        long latestArrival
    ) => new(
        Utc(0),
        GraphJourneyStartMode.AtOrAfter,
        GraphJourneyWaitMode.Forbidden,
        objective,
        latestFirstDeparture: Utc(latestDeparture),
        latestArrival: Utc(latestArrival));

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private static void Closed(
        GraphJourneyReadSourceFixture<string> source
    )
    {
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.Equal(source.JourneyOpenCalls, source.JourneyDisposeCalls);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    private sealed class AgendaProbeWork : GraphJourneyWork<string, int>
    {
        internal AgendaProbeWork(
            GraphExecutionScope execution,
            GraphJourneyStateStore<string, int> state,
            int parent,
            GraphJourneyPriority priority,
            bool boundary
        ) : base(execution, state, parent, priority)
        {
            IsBoundaryWork = boundary;
        }

        internal int DisposalCount { get; private set; }
        internal override bool IsBoundaryWork { get; }

        protected override ValueTask<Exception?> CloseAsync(
            Exception? primary
        )
        {
            DisposalCount++;

            return ValueTask.FromResult(primary);
        }
    }

    private sealed class RebuildClock : TimeProvider
    {
        private readonly CancellationTokenSource _operation;

        private int _armedReads;
        private long _ticks;

        public RebuildClock(
            CancellationTokenSource operation
        )
        {
            _operation = operation;
        }

        internal bool Armed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            if (Armed && ++_armedReads == 2)
            {
                _operation.Cancel();
            }

            return ++_ticks;
        }
    }
}
