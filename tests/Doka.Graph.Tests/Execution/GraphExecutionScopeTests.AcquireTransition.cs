namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Theory]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void AcquireTransition_AResolvedCardinalOnlyBudget_DoesNotInventTimeAccounting(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var options = GraphQueryOptions.Resolve(OptionsFor(dimension, 1));
        var scope = new GraphExecutionScope(
            options,
            timeProvider: new ForbiddenTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.AcquireTransition();
        scope.Retain(1);
        scope.Checkpoint(TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(options.MaxElapsedTime);
        Assert.Equal(
            dimension is GraphBudgetKind.ExaminedTransitions
                ? 1L
                : null,
            scope.ExaminedTransitions);

        Assert.Equal(
            dimension is GraphBudgetKind.RetainedSearchStates
                ? 1L
                : null,
            scope.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void AcquireTransition_ACardinalBudget_DoesNotActivateAnElapsedClock(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            OptionsFor(dimension, 1),
            timeProvider: new ForbiddenTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.AcquireTransition();
        scope.Retain(1);

        // Assert
        Assert.Equal(
            dimension is GraphBudgetKind.ExaminedTransitions
                ? 1L
                : null,
            scope.ExaminedTransitions);

        Assert.Equal(
            dimension is GraphBudgetKind.RetainedSearchStates
                ? 1L
                : null,
            scope.RetainedRecords);
    }

    [Fact]
    public void AcquireTransition_TheExactTransitionLimit_StillAllowsTheFinalProofCheckpoint()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 2 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.AcquireTransition();
        scope.AcquireTransition();
        var proofError = Record.Exception(scope.Checkpoint);
        var nextError = Record.Exception(scope.AcquireTransition);

        // Assert
        Assert.Null(proofError);
        Assert.Equal(2, scope.ExaminedTransitions);
        var failure = Assert.IsType<GraphBudgetExceededException>(nextError);
        Assert.Equal(GraphErrorCode.BudgetExceeded, failure.Code);
        Assert.Equal(GraphBudgetKind.ExaminedTransitions, failure.Budget);
        Assert.Equal(GraphStopReason.TransitionLimit, failure.StopReason);
    }

    [Fact]
    public void AcquireTransition_ReleasingRecords_DoesNotRefundExaminedTransitions()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 2,
                MaxRetainedSearchStates = 2,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.AcquireTransition();
        scope.Retain(2);
        scope.Release(2);
        scope.AcquireTransition();
        var error = Record.Exception(scope.AcquireTransition);

        // Assert
        Assert.Equal(2, scope.ExaminedTransitions);
        Assert.Equal(0, scope.RetainedRecords);
        Assert.IsType<GraphBudgetExceededException>(error);
    }

    [Fact]
    public void AcquireTransition_SeparateExecutionScopes_DoNotResumePreviousConsumption()
    {
        // Arrange
        var options = new GraphQueryOptions { MaxExaminedTransitions = 1 };
        var previous = new GraphExecutionScope(
            options,
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        previous.AcquireTransition();

        // Act
        var next = new GraphExecutionScope(
            options,
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        next.AcquireTransition();

        // Assert
        Assert.Equal(1, previous.ExaminedTransitions);
        Assert.Equal(1, next.ExaminedTransitions);
    }
}
