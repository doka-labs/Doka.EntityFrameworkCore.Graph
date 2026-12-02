namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceOccurrenceTests
{
    [Fact]
    public void HasNextFor_OriginalUtcIndices_AreNotReconstructedFromAConnectedUnion()
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(0, 3, 1, 3);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var selector = new UtcPeriodOccurrenceCursor(rule, new GraphPeriodicIndexRange(0, 2), execution);
        List<GraphRecurrenceOccurrence> rows = [];

        // Act
        while (selector.HasNextFor(TestContext.Current.CancellationToken))
        {
            execution.Retain(1);
            rows.Add(selector.ReadNextFor(TestContext.Current.CancellationToken));
            execution.Release(1);
        }

        selector.Dispose();
        using var availability = new UtcPeriodCursor(rule, new GraphTickRange(0, 5));
        var union = availability.ReadNext();

        // Assert
        Assert.Collection(
            rows,
            row =>
            {
                Assert.Equal(0, row.Position);
                Assert.Equal(1, row.ValidOccurrenceNumber);
                Assert.Equal(0, row.OriginalStart);
                Assert.Equal(3, row.OriginalEnd);
            },
            row =>
            {
                Assert.Equal(1, row.Position);
                Assert.Equal(2, row.ValidOccurrenceNumber);
                Assert.Equal(1, row.OriginalStart);
                Assert.Equal(4, row.OriginalEnd);
            },
            row =>
            {
                Assert.Equal(2, row.Position);
                Assert.Equal(3, row.ValidOccurrenceNumber);
                Assert.Equal(2, row.OriginalStart);
                Assert.Equal(5, row.OriginalEnd);
            });

        Assert.Equal((Int128)0, union.Start);
        Assert.Equal((Int128)5, union.End);
        Assert.False(availability.HasNext);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
