namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly int[] s_expectedReadCounts = [0, 1, 1, 1, 1];

    private static (int Initial, int Child, int Replacement) RetainedReconstructionHistory(
        GraphJourneyStateStore<string, int> state
    )
    {
        var initial = state.Initial(Node("A"));
        var x = Add(state, initial, "X", 10, 0, 0);
        var old = Add(state, x, "B", 11, 0, 1);
        var child = Add(state, old, "D", 12, 1, 2);
        var cleanup = state.CaptureRelease(x, null);
        cleanup = state.CaptureRelease(old, cleanup);
        GraphReadCleanup.Throw(cleanup);
        var replacement = Add(state, initial, "B", 13, 0, 1);

        return (initial, child, replacement);
    }

    private static int Add(
        GraphJourneyStateStore<string, int> state,
        int parent,
        string node,
        int original,
        long departure,
        long arrival
    )
    {
        var edge = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                node,
                original,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node(node),
            TimeSpan.FromTicks(arrival - departure));

        long waiting;
        long first;
        long hops;

        {
            ref readonly var prefix = ref state.Borrow(parent);
            waiting = prefix.IsInitial
                ? 0
                : prefix.TotalWait + departure - prefix.Arrival;

            first = prefix.IsInitial
                ? departure
                : prefix.FirstDeparture;

            hops = prefix.Hops + 1;
        }

        return state.TryAdd(
            parent,
            in edge,
            departure,
            arrival,
            first,
            waiting,
            hops,
            default);
    }

    private static JourneyOracleEdge Original(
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

    private static GraphJourneyEdgeFacts<string, int> Facts(
        string neighbor,
        int key
    ) => new(
        new GraphArc<string, int>(
            neighbor,
            key,
            EdgeKind.Directed,
            false,
            true,
            true,
            false),
        Node(neighbor),
        TimeSpan.Zero);

    private static GraphJourneyNodeFacts<string> Node(
        string key
    ) => GraphJourneyReadSourceFixture<string>.Node(key);

    private static GraphJourneyTraversal<string, string, int> Traversal(
        GraphJourneyReadSourceFixture<string> source
    ) => new(source, reductions: GraphJourneyReduction.None);

    private static GraphJourneyRequest Request() => new(
        Utc(0),
        GraphJourneyStartMode.Exact,
        GraphJourneyWaitMode.Allowed,
        GraphJourneyObjective.EarliestArrival);

    private static GraphQueryOptions Measured() => new() { MaxRetainedSearchStates = 1000 };

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private sealed class OwnedWork
        : GraphJourneyWork<string, int>
    {
        public OwnedWork(
            GraphExecutionScope execution,
            GraphJourneyStateStore<string, int> state,
            int parent,
            GraphJourneyPriority? priority = null
        )
            : base(execution, state, parent, priority ?? new GraphJourneyPriority(0, 1)) { }
    }

    private sealed class ManualClock : TimeProvider
    {
        internal long Ticks { get; set; }

        internal Func<long>? Observe { get; init; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Observe?.Invoke() ?? Ticks;
    }

    private sealed class AvailabilityReads : IGraphJourneyAvailabilitySource
    {
        private readonly IGraphJourneyAvailabilitySource _inner;

        public AvailabilityReads(
            IGraphJourneyAvailabilitySource inner
        )
        {
            _inner = inner;
        }

        internal int ReadCalls { get; private set; }

        public bool IsUnbounded => _inner.IsUnbounded;

        public async ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => new Cursor(this, await _inner.OpenAsync(demand, execution, cancellationToken));

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly IGraphJourneyAvailabilityCursor _inner;
            private readonly AvailabilityReads _owner;

            public Cursor(
                AvailabilityReads owner,
                IGraphJourneyAvailabilityCursor inner
            )
            {
                _owner = owner;
                _inner = inner;
            }

            public GraphJourneyTemporalCoverage Coverage => _inner.Coverage;

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _owner.ReadCalls++;

                return _inner.ReadAsync(maximumWindows, cancellationToken);
            }

            public ValueTask DisposeAsync() => _inner.DisposeAsync();
        }
    }
}
