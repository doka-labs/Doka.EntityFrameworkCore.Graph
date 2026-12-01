namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void SetTimestamp_AnElapsedDeltaBeyondTheSignedRange_DoesNotBecomeNegative()
    {
        // Arrange
        var clock = new ManualTimeProvider(1, long.MinValue);
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.MaxValue,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        clock.SetTimestamp(long.MaxValue);
        var error = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
    }
}
