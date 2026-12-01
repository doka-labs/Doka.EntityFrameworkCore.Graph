namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Fact]
    public async Task Advance_StreamClockStartsAtFirstDemandAnd_IncludesConsumerPause()
    {
        // Arrange
        var clock = new TraversalTestClock();
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source, timeProvider: clock);
        var options = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(10),
            MaxRetainedSearchStates = 100,
        };

        var stream = traversal.ReachableStream(
            0,
            includeAnchor: true,
            options: options,
            direction: GraphTraversalDirection.Forward,
            outputPredicate: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        clock.Advance(100);
        var enumerator = stream.GetAsyncEnumerator(TestContext.Current.CancellationToken);
        var first = await enumerator.MoveNextAsync();
        var firstValue = enumerator.Current;
        clock.Advance(10);
        var failure = await Record.ExceptionAsync(async () => await enumerator.MoveNextAsync());
        await enumerator.DisposeAsync();

        // Assert
        Assert.True(first);
        Assert.Equal(0, firstValue.Key);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }
}
