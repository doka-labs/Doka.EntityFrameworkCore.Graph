namespace Doka.Graph.Tests;

public sealed partial class GraphDurationSourceObservationTests
{
    internal static void AssertClosed(
        GraphExecutionObservations.Snapshot snapshot,
        GraphExecutionScope execution
    )
    {
        GraphExecutionObservationsTests.AssertLedger(snapshot, 0, snapshot.ObservedPeak);
        Assert.Equal(
            0,
            snapshot.Role(GraphRetainedRole.Unclassified)
                .Acquired);

        Assert.True(execution.RetainedRecords is null or 0);

        foreach (var capacity in snapshot.Capacities)
        {
            Assert.Equal(0, capacity.Current);
        }
    }

    private static GraphExecutionScope Scope(
        GraphExecutionObservations observations,
        long? limit,
        CancellationToken cancellationToken
    ) => new(
        new GraphQueryOptions
        {
            MaxRetainedSearchStates = limit,
            MaxExaminedTransitions = 0,
        },
        observations: observations,
        timeProvider: null,
        cancellationToken: cancellationToken);

    private static DateTime Utc(
        long value
    ) => GraphDurationContributionTests.Utc(value);

    private static GraphDurationSection.Constant Constant(
        long start,
        long end,
        long ticks
    ) => new(new GraphTimeWindow(Utc(start), Utc(end)), TimeSpan.FromTicks(ticks));

    private static GraphRecurringDurationSource MinimalUtcSource() => new(
        GraphDurationContributionTests.Template(Constant(0, 1, 1)),
        GraphDurationContributionTests.Rule(0, 1, 2, 1001));

    private static GraphRecurringDurationSource CutSource(
        IGraphJourneyAvailabilitySource cuts
    ) => new(
        GraphDurationContributionTests.Template(Constant(0, 10, 1)),
        GraphDurationContributionTests.Rule(0, 10, 20, 1),
        cuts);

    private static async Task<(GraphDurationContribution[] Rows, GraphJourneyTemporalCoverage Coverage)> DrainAsync(
        IGraphDurationContributionSource source,
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Retain(1, GraphRetainedRole.SourceCursor);
        IGraphDurationContributionCursor? cursor = null;
        Exception? failure = null;
        List<GraphDurationContribution> rows = [];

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
}
