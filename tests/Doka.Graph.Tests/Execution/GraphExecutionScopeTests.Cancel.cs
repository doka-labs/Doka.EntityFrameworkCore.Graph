namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void Cancel_Cleanup_CanReleaseRecordsAfterCancellation()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var scope = new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 2 }, cancellation.Token);
        scope.Retain(2);

        // Act
        cancellation.Cancel();
        var releaseError = Record.Exception(() => scope.Release(2));
        var executionError = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.Null(releaseError);
        Assert.Equal(0, scope.RetainedRecords);
        Assert.IsType<OperationCanceledException>(executionError);
    }
}
