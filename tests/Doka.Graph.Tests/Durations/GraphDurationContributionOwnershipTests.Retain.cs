namespace Doka.Graph.Tests;

public sealed partial class GraphDurationContributionOwnershipTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public async Task Retain_ExactOutputOverlap_IsReservedBeforeTheNextRow(
        long capacity,
        bool completes
    )
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(
                new GraphDurationSection.Constant(
                    new GraphTimeWindow(
                        GraphDurationContributionTests.Utc(0),
                        GraphDurationContributionTests.Utc(1)),
                    TimeSpan.FromTicks(1))),
            GraphDurationContributionTests.Rule(0, 1, 2, 1));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = capacity },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        IGraphDurationContributionCursor? cursor = null;
        var reserved = false;
        var count = 0;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            execution.Retain(1);
            reserved = true;
            cursor = await source.OpenAsync(new GraphTickRange(0, 1), execution, TestContext.Current.CancellationToken);

            while (await cursor.ReadAsync(1, TestContext.Current.CancellationToken) is { } batch)
            {
                using (batch)
                {
                    count += batch.Count;
                }
            }
        });

        var cleanup = await GraphReadCleanup.CaptureAsync(cursor, null);

        if (reserved)
        {
            execution.Release(1);
        }

        // Assert
        Assert.Null(cleanup);
        Assert.Equal(completes, error is null);
        Assert.Equal(
            completes
                ? 1
                : 0,
            count);

        Assert.Equal(0, execution.RetainedRecords);

        if (!completes)
        {
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }
    }
}
