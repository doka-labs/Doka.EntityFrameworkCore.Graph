namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyRangeTests
{
    [Theory]
    [InlineData(6, false)]
    [InlineData(7, true)]
    public async Task ReadAsync_TailHandoffCountsBothInputRowsAndCopiedRowsUntilTheirOwners_Close(
        long capacity,
        bool complete
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var k = (BigInteger)maximum + 1;
        var source = new QualifiedTail(
        [
            new GraphJourneyTemporalRange(maximum, k), new GraphJourneyTemporalRange(k + 5, k + 6),
        ]);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = capacity },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // WHY: This consumer owns the helper record. Peak7 is helper1 + cursor1 + input batch1
        // + two input rows + two copied rows; cursor/input retirement leaves helper1 + copies2.
        execution.Retain(1);
        var tail = new GraphJourneyTargetTail(source, execution, new GraphJourneyDiagnostics());

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await tail.ReadAsync(TestContext.Current.CancellationToken));

        var held = execution.RetainedRecords;
        var ready = tail.IsComplete;
        var copied = ready
            ? tail.Windows.Length
            : 0;

        await tail.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(complete, ready);
        Assert.Equal(capacity, execution.PeakRetainedRecords);
        Assert.Equal(
            complete
                ? 3
                : 1,
            held);

        Assert.Equal(
            complete
                ? 2
                : 0,
            copied);

        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);

        if (complete)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }
    }
}
