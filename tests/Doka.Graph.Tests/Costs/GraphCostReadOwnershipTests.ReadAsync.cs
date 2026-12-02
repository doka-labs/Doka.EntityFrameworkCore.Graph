namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
    /// <summary>Stops a canceled read demand before dispatch when the operation has a separate token.</summary>
    [Fact]
    public async Task ReadAsync_CanceledDemand_DoesNotDispatchAnotherWeightedReadOrAbandonItsCursor()
    {
        // Arrange
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // WHY: Demand cancellation must be observed even when the operation itself cannot be canceled.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: CancellationToken.None);

        var source = new GraphCostReadSourceFixture<int, long>(
            [0, 1],
            [new CostTestEdge<int, long>(1, 0, 1, 1)]);

        var expansion = new GraphCostExpansion<string, int, int, long>(execution);
        await expansion.OpenAsync(source, 0, GraphTraversalDirection.Forward, TestContext.Current.CancellationToken);

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        demand.Cancel();

        // Act
        var failure = await Record.ExceptionAsync(async () => await expansion.ReadAsync(demand.Token));
        var completed = await expansion.CloseAsync(failure);

        // Assert
        var canceled = Assert.IsType<OperationCanceledException>(completed, exactMatch: false);
        Assert.Equal(demand.Token, canceled.CancellationToken);
        Assert.False(execution.CancellationToken.CanBeCanceled);
        Assert.Equal(0, source.CostReadCalls);
        Assert.Equal(1, source.CostDisposeCalls);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(expansion.CleanupFailed);
    }
}
