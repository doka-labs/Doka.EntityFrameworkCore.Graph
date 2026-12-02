namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Fact]
    public async Task MoveNextAsync_EarlyStreamDisposal_ReleasesHeldOutputAndAllReadOwners()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };
        var enumerator = traversal
            .ReachableStream(
                0,
                options: options,
                direction: GraphTraversalDirection.Forward,
                includeAnchor: false,
                outputPredicate: null,
                cancellationToken: TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        // Act
        var first = await enumerator.MoveNextAsync();
        var value = enumerator.Current;
        var liveBeforeDispose = source.LiveCursors;
        await enumerator.DisposeAsync();

        // Assert
        Assert.True(first);
        Assert.Equal(1, value.Key);
        Assert.Equal(1, liveBeforeDispose);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }

    [Fact]
    public async Task MoveNextAsync_Stream_ReleaseInvariantFaultCannotBeMaskedByCursorCleanupFailure()
    {
        // Arrange
        var nativeCleanup = new InvalidOperationException("native cleanup");
        var source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            DisposeFailure = nativeCleanup,
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };
        var enumerator = traversal
            .ReachableStream(
                0,
                options: options,
                direction: GraphTraversalDirection.Forward,
                includeAnchor: false,
                outputPredicate: null,
                cancellationToken: TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        // Act
        var first = await enumerator.MoveNextAsync();
        var execution = source.LastExecution!;

        // WHY: Deliberately steal all reservations to force release faults in every held owner.
        execution.Release(execution.RetainedRecords!.Value);
        var failure = await Record.ExceptionAsync(async () => await enumerator.DisposeAsync());

        // Assert
        Assert.True(first);
        var failures = Assert
            .IsType<AggregateException>(failure)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(nativeCleanup, failures);
        Assert.Equal(5, failures.Count);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }
}
