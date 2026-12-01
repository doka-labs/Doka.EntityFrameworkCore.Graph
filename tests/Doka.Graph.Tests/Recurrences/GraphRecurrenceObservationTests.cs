namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceObservationTests
{
    private static GraphExecutionScope Scope(
        GraphExecutionObservations observations,
        long limit = 128
    ) => new(
        new GraphQueryOptions
        {
            MaxRetainedSearchStates = limit,
            MaxExaminedTransitions = 0,
        },
        observations: observations,
        timeProvider: null,
        cancellationToken: TestContext.Current.CancellationToken);

    private static PreparedCalendarRecurrence ClockRule(
        DateTime day,
        GraphClockGap gap,
        GraphClockFold fold = GraphClockFold.Earlier
    ) => CalendarTestFixtures.Prepare(
        CalendarTestFixtures.ClockZone(),
        day,
        new GraphCalendarWindow.StartWithDuration(new TimeSpan(2, 15, 0), TimeSpan.FromMinutes(10)),
        gap: gap,
        fold: fold,
        bounds: new GraphRecurrenceBounds(1, null, null));

    private static async Task<(GraphJourneyTemporalRange[] Rows, GraphJourneyTemporalCoverage Coverage)> DrainAsync(
        GraphRecurrenceAvailabilitySource source,
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        IGraphJourneyAvailabilityCursor? cursor = null;
        Exception? failure = null;
        List<GraphJourneyTemporalRange> rows = [];

        try
        {
            cursor = await source.OpenAsync(demand, execution, cancellationToken);

            while (await cursor.ReadAsync(8, cancellationToken) is { } batch)
            {
                using (batch)
                {
                    for (var index = 0; index < batch.Count; index++)
                    {
                        rows.Add(batch[index]);
                    }
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup.CaptureAsync(cursor, failure);
        failure = GraphReadCleanup.Release(execution, 1, failure, GraphRetainedRole.SourceCursor);
        GraphReadCleanup.Throw(failure);

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return (rows.ToArray(), cursor!.Coverage);
    }

    /// <summary>Cancels at a real checkpoint only after the actual optional ledger contains a gap cell.</summary>
    private sealed class GapCancellationClock : TimeProvider
    {
        private readonly CancellationTokenSource _cancellation;
        private readonly GraphExecutionObservations _observations;

        internal GapCancellationClock(
            GraphExecutionObservations observations,
            CancellationTokenSource cancellation
        )
        {
            _observations = observations;
            _cancellation = cancellation;
        }

        internal bool SawZoneCell { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            if (!SawZoneCell
                && _observations
                    .Capture()
                    .Role(GraphRetainedRole.ZoneCell)
                    .Current
                > 0)
            {
                SawZoneCell = true;
                _cancellation.Cancel();
            }

            return 0;
        }
    }
}
