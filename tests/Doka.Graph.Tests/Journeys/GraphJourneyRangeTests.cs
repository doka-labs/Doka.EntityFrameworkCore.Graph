namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyRangeTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>Receives diagnostic evidence for source-demand scheduling regressions.</summary>
    public GraphJourneyRangeTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    private void WriteSourceObservation(
        GraphJourneyRequest request,
        GraphJourneyReadSourceFixture<string> source,
        RecordingAvailability target,
        GraphJourneyExploration<string, string, int>? actual,
        Exception? error
    )
    {
        _output.WriteLine(
            $"objective={request.Objective}; complete={actual?.IsComplete}; stop={actual?.StopReason}; "
            + $"work={source.LastExecution?.ExaminedTransitions}; peak={source.LastExecution?.PeakRetainedRecords}; "
            + $"opens={target.OpenCalls}; ordinary={target.OrdinaryOpenCalls}; tails={target.DedicatedTailOpenCalls}; "
            + $"error={error?.GetType().Name ?? "none"}.");

        for (var index = 0; index < target.Demands.Count; index++)
        {
            var demand = target.Demands[index];
            _output.WriteLine($"target demand {index}: [{demand.StartInclusive},{demand.EndExclusive}).");
        }
    }

    private static void AssertSchedulingOwnersReleased(
        GraphJourneyReadSourceFixture<string> source,
        RecordingAvailability target
    )
    {
        Assert.NotNull(source.LastExecution);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, target.LiveCursors);
    }

    private static GraphJourneyReadSourceFixture<string> Direct(
        TimeSpan duration,
        IGraphJourneyAvailabilitySource? availability = null
    ) => new(
        [Node("S"), Node("T")],
        [new JourneyTestEdge<string>(11, "S", "T", duration, Availability: availability)]);

    private static JourneyTestEdge<string> Edge(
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
        TimeSpan.FromTicks(duration),
        Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(first, end)]));

    private static GraphJourneyNodeFacts<string> Node(
        string key,
        IGraphJourneyAvailabilitySource? availability = null
    ) => GraphJourneyReadSourceFixture<string>.Node(key, availability);

    private static GraphJourneyRequest Request(
        long reference,
        GraphJourneyStartMode start,
        GraphJourneyObjective objective
    ) => new(Utc(reference), start, GraphJourneyWaitMode.Allowed, objective);

    private static GraphJourneyTraversal<string, string, int> Traversal(
        GraphJourneyReadSourceFixture<string> source
    ) => new(source);

    private static GraphQueryOptions Measured() => new() { MaxRetainedSearchStates = 10_000 };

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private enum TailFault
    {
        PrematureEof,
        RequestedMismatch,
        SourceError,
        OwnedReadBudget,
        OwnedCleanupBudget,
        OwnedAsyncCleanupBudget,
        SourceAndCleanup,
    }

    private sealed class TailClock : TimeProvider
    {
        internal long Ticks { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Ticks;
    }

    private sealed class IncompleteTail : IGraphJourneyAvailabilitySource
    {
        public bool IsUnbounded => false;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(demand, execution));

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;

            public Cursor(
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _demand = demand;
                _execution = execution;
                Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
            }

            public GraphJourneyTemporalCoverage Coverage { get; private set; }

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);
                var batch = new GraphJourneyWindowBatch(_execution, 1);

                try
                {
                    batch.Append(null, GraphTickRange.MaximumExclusive);
                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, false, true);

                    return ValueTask.FromResult<GraphJourneyWindowBatch?>(batch);
                }
                catch (Exception primary)
                {
                    GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                    throw;
                }
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class TargetProbe : IGraphJourneyAvailabilitySource
    {
        internal int OpenCalls { get; private set; }

        internal GraphTickRange LastDemand { get; private set; }

        public bool IsUnbounded => false;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            execution.Checkpoint(cancellationToken);
            OpenCalls++;
            LastDemand = demand;

            return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(demand, execution));
        }

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;

            public Cursor(
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _demand = demand;
                _execution = execution;
            }

            public GraphJourneyTemporalCoverage Coverage => new(_demand, _demand.EndExclusive, true);

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
