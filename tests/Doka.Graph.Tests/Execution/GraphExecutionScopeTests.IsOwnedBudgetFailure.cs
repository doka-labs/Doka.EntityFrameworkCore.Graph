namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void IsOwnedBudgetFailure_ActualBudgetFailure_BelongsOnlyToItsOriginatingExecution(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var captured = CaptureActualBudgetFailure(dimension);
        var other = new GraphExecutionScope(
            OptionsFor(dimension, 0),
            timeProvider: new ManualTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var ownedByOrigin = captured.Execution.IsOwnedBudgetFailure(captured.Failure);
        var ownedByOther = other.IsOwnedBudgetFailure(captured.Failure);

        // Assert
        Assert.True(ownedByOrigin);
        Assert.False(ownedByOther);
        Assert.Same(captured.Execution, captured.Failure.ExecutionOwner);
        Assert.Equal(dimension, captured.Failure.Budget);
        Assert.Equal(0, ReadLimit(captured.Failure.EffectiveLimits, dimension));
        Assert.Equal(
            dimension is GraphBudgetKind.ElapsedTime
                ? TimeSpan.Zero
                : null,
            captured.Failure.EffectiveLimits.MaxElapsedTime);

        Assert.Equal(
            dimension is GraphBudgetKind.ExaminedTransitions
                ? 0L
                : null,
            captured.Failure.EffectiveLimits.MaxExaminedTransitions);

        Assert.Equal(
            dimension is GraphBudgetKind.RetainedSearchStates
                ? 0L
                : null,
            captured.Failure.EffectiveLimits.MaxRetainedSearchStates);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void IsOwnedBudgetFailure_IndependentlyCreatedBudgetMarkers_BelongToNoExecution(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var marker = new GraphBudgetExceededException(
            dimension,
            OptionsFor(dimension, 0),
            "Independent budget marker.");

        var execution = new GraphExecutionScope(
            OptionsFor(dimension, 0),
            timeProvider: new ManualTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var owned = execution.IsOwnedBudgetFailure(marker);

        // Assert
        Assert.False(owned);
        Assert.Null(marker.ExecutionOwner);
    }
}
