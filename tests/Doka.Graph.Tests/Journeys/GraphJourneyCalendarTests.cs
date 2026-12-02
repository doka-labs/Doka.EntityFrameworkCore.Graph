namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyCalendarTests
{
    private static string FormatDemands(
        List<GraphTickRange> demands
    )
    {
        var output = new StringBuilder();

        for (var index = 0; index < demands.Count; index++)
        {
            if (index > 0)
            {
                output.Append(", ");
            }

            output
                .Append('[')
                .Append(demands[index].StartInclusive)
                .Append(',')
                .Append(demands[index].EndExclusive)
                .Append(')');
        }

        return output.ToString();
    }

    private static GraphJourneyReadSourceFixture<string> ConstantCalendar(
        PreparedCalendarRecurrence rule,
        long duration
    ) => new(
        [Node("S"), Node("T")],
        [
            new JourneyTestEdge<string>(
                11,
                "S",
                "T",
                TimeSpan.FromTicks(duration),
                Availability: new GraphRecurrenceAvailabilitySource(rule)),
        ]);

    private static GraphJourneyReadSourceFixture<string> Source(
        IGraphDurationContributionSource duration,
        IGraphJourneyAvailabilitySource availability
    ) => new(
        [Node("S"), Node("T")],
        [new JourneyTestEdge<string>(11, "S", "T", DurationSource: duration, Availability: availability)]);

    private static GraphJourneyNodeFacts<string> Node(
        string key
    ) => GraphJourneyReadSourceFixture<string>.Node(key);

    private static GraphJourneyRequest Exact(
        long reference
    ) => new(
        Utc(reference),
        GraphJourneyStartMode.Exact,
        GraphJourneyWaitMode.Allowed,
        GraphJourneyObjective.EarliestArrival);

    private static async Task<GraphJourneyResult<string, string, int>> Execute(
        GraphJourneyReadSourceFixture<string> source,
        GraphJourneyRequest request,
        CancellationToken cancellationToken
    ) => await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
        "S",
        "T",
        request,
        options: new GraphQueryOptions { MaxRetainedSearchStates = 10_000 },
        direction: GraphTraversalDirection.Forward,
        cancellationToken: cancellationToken);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private sealed class AvailabilityRecorder : IGraphJourneyAvailabilitySource
    {
        private readonly IGraphJourneyAvailabilitySource _inner;

        public AvailabilityRecorder(
            IGraphJourneyAvailabilitySource inner
        )
        {
            _inner = inner;
        }

        internal List<GraphTickRange> Demands { get; } = [];

        public bool IsUnbounded => _inner.IsUnbounded;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            Demands.Add(demand);

            return _inner.OpenAsync(demand, execution, cancellationToken);
        }
    }

    private sealed class DurationRecorder : IGraphDurationContributionSource
    {
        private readonly IGraphDurationContributionSource _inner;

        public DurationRecorder(
            IGraphDurationContributionSource inner
        )
        {
            _inner = inner;
        }

        internal List<GraphTickRange> Demands { get; } = [];

        public ValueTask<IGraphDurationContributionCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            Demands.Add(demand);

            return _inner.OpenAsync(demand, execution, cancellationToken);
        }
    }
}
