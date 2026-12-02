namespace Doka.Graph.Tests;

/// <summary>Collects handed-off rows as host output; expected duration values remain literal in each test.</summary>
internal static class DurationContributionFixture
{
    internal static async Task<(
        GraphDurationContribution[] Rows,
        GraphJourneyTemporalCoverage Coverage,
        long? Retained
        )> DrainAsync(
        IGraphDurationContributionSource source,
        GraphTickRange demand,
        CancellationToken cancellationToken
    )
    {
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: cancellationToken);

        execution.Retain(1);
        IGraphDurationContributionCursor? cursor = null;
        List<GraphDurationContribution> rows = [];

        Exception? failure = null;

        try
        {
            cursor = await source.OpenAsync(demand, execution, cancellationToken);

            while (await cursor.ReadAsync(1, cancellationToken) is { } batch)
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
        failure = GraphReadCleanup.Release(execution, 1, failure);
        GraphReadCleanup.Throw(failure);

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return (rows.ToArray(), cursor!.Coverage, execution.RetainedRecords);
    }

    internal static BigInteger?[] Values(
        GraphDurationContribution[] rows,
        long start,
        int count
    )
    {
        var values = new BigInteger?[count];

        for (var offset = 0; offset < count; offset++)
        {
            foreach (var row in rows)
            {
                if (row.Domain.Contains(start + offset))
                {
                    var value = GraphDurationArithmetic.EvaluateTicks(row.Function, start + offset, row.OriginShift);
                    Assert.True(values[offset] is null || values[offset] == value);
                    values[offset] = value;
                }
            }
        }

        return values;
    }

    internal static async Task<GraphJourneyTemporalRange[]> WindowsAsync(
        IGraphJourneyAvailabilitySource source,
        GraphTickRange demand,
        CancellationToken cancellationToken
    )
    {
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: cancellationToken);

        execution.Retain(1);
        var cursor = await source.OpenAsync(demand, execution, cancellationToken);
        List<GraphJourneyTemporalRange> rows = [];

        try
        {
            while (await cursor.ReadAsync(1, cancellationToken) is { } batch)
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
        finally
        {
            await cursor.DisposeAsync();
            execution.Release(1);
        }

        Assert.Equal(0, execution.RetainedRecords);

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return rows.ToArray();
    }
}
