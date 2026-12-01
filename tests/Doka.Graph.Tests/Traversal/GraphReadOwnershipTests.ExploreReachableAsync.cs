namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Fact]
    public async Task ExploreReachableAsync_ExploratorySet_TransfersOnlyOutputsAlreadyRetainedBeforeTheStop()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 8 };

        // Act
        var result = await traversal.ExploreReachableAsync(
            0,
            options: options,
            direction: GraphTraversalDirection.Forward,
            includeAnchor: false,
            outputPredicate: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            1,
            Assert.Single(result)
                .Key);

        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.RetainedStateLimit, result.StopReason);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task
        ExploreReachableAsync_AccountingInvariantFaults_StillAttemptEveryOwnerAndPreserveTheNativeCleanupFailure()
    {
        // Arrange
        var nativeCleanup = new InvalidOperationException("native cleanup");
        GraphReadSourceFixture<int>? source = null;
        source = new GraphReadSourceFixture<int>(s_nodesZeroOne, new[] { new TestEdge<int>(1, 0, 1) })
        {
            DisposeFailure = nativeCleanup,
            OnDispose = () =>
            {
                // WHY: Deliberately violate source ownership to probe exceptional release, not normal accounting.
                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                var execution = source!.LastExecution!;
                execution.Release(execution.RetainedRecords!.Value);
            },
        };

        var traversal = new GraphTraversal<string, int, int>(source);
        var options = new GraphQueryOptions { MaxRetainedSearchStates = 100 };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.ExploreReachableAsync(
                0,
                options: options,
                direction: GraphTraversalDirection.Forward,
                includeAnchor: false,
                outputPredicate: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var failures = Assert
            .IsType<AggregateException>(failure)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(nativeCleanup, failures);
        Assert.Equal(4, failures.Count);
        Assert.Equal(0, source.LiveCursors);
        Assert.False(source.ReaderOpen);
    }
}
