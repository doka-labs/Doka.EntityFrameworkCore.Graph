namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceOwnershipTests
{
    [Fact]
    public async Task CollectAsync_AbsentTimeBudget_NeverConsultsTheSuppliedClock()
    {
        // Arrange
        var clock = new GraphRecurrenceTestFixtures.ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 16,
                MaxExaminedTransitions = 0,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 2, 4, 3));
        var cursor = rule.Open(new GraphTickRange(0, 12), execution);

        // Act
        var result = await GraphRecurrenceTestFixtures.CollectAsync(
            cursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(0, clock.Reads);
        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(new[] { new GraphTickRange(0, 2), new GraphTickRange(4, 6), new GraphTickRange(8, 10) }, result);
    }

    [Fact]
    public async Task CollectAsync_ExceptionReader_IsBoundedAndClosedBeforeFurtherSourceWork()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cuts = new ProbeRecurrenceExceptions(GraphRecurrenceTestFixtures.Cuts(1, 2, 5, 6));
        var source = new ProbeRecurrenceRanges(
            new GraphRecurrenceSegment(0, 3),
            new GraphRecurrenceSegment(4, 7),
            new GraphRecurrenceSegment(8, 11));

        source.BeforeRead = () => Assert.False(cuts.ReadInProgress);
        var request = new GraphTickRange(0, 12);
        var cursor = new GraphRecurrenceCursor(source, request, request, execution, cuts);

        // Act
        var result = await GraphRecurrenceTestFixtures.CollectAsync(
            cursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(
            new[]
            {
                new GraphTickRange(0, 1),
                new GraphTickRange(2, 3),
                new GraphTickRange(4, 5),
                new GraphTickRange(6, 7),
                new GraphTickRange(8, 11),
            },
            result);

        Assert.Equal(1, cuts.OpenCalls);
        Assert.Equal(3, cuts.ReadCalls);
        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
