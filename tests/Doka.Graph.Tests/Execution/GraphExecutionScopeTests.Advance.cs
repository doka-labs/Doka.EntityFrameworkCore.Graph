namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void Advance_Cleanup_CanReleaseRecordsAfterTheTimeLimit()
    {
        // Arrange
        var clock = new ManualTimeProvider();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 2,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.Retain(2);

        // Act
        clock.Advance(10);
        var releaseError = Record.Exception(() => scope.Release(2));
        var executionError = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.Null(releaseError);
        Assert.Equal(0, scope.RetainedRecords);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(executionError)
                .Budget);
    }

    [Fact]
    public void Advance_ConsumerPauseTime_DoesNotResetAtTheNextCheckpoint()
    {
        // Arrange
        var clock = new ManualTimeProvider();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxExaminedTransitions = 2,
                MaxRetainedSearchStates = 1,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        clock.Advance(2);
        scope.AcquireTransition();
        scope.Retain(1);
        clock.Advance(8);
        var error = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(1, scope.ExaminedTransitions);
        Assert.Equal(1, scope.RetainedRecords);
    }

    [Fact]
    public void Advance_OrdinarySignedTimestampWrap_RetainsElapsedTime()
    {
        // Arrange
        var clock = new ManualTimeProvider(timestamp: long.MaxValue - 3);
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        clock.Advance(9);
        var before = Record.Exception(scope.Checkpoint);
        clock.Advance(1);
        var atLimit = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.Null(before);
        Assert.IsType<GraphBudgetExceededException>(atLimit);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void Advance_ActualFailure_RetainsTheSameResolvedCallDefaultAndHardLimits(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var call = new GraphQueryOptions { MaxExaminedTransitions = 3 };
        var defaults = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(30),
            MaxExaminedTransitions = 7,
            MaxRetainedSearchStates = 5,
        };

        var hard = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(20),
            MaxExaminedTransitions = 2,
            MaxRetainedSearchStates = 4,
        };

        var resolved = GraphQueryOptions.Resolve(call, defaults, hard);
        var clock = new ManualTimeProvider();
        var execution = new GraphExecutionScope(
            resolved,
            timeProvider: clock,
            observations: null,
            cancellationToken: cancellationToken);

        // Act
        var error = Record.Exception(() =>
        {
            switch (dimension)
            {
                case GraphBudgetKind.ElapsedTime:
                    clock.Advance(20);
                    execution.Checkpoint(cancellationToken);

                    break;

                case GraphBudgetKind.ExaminedTransitions:
                    execution.AcquireTransition();
                    execution.AcquireTransition();
                    execution.AcquireTransition();

                    break;

                case GraphBudgetKind.RetainedSearchStates:
                    execution.Retain(5);

                    break;
                default:
                    // WHY: Each theory case must trigger one of the declared execution-budget boundaries.
                    throw new ArgumentOutOfRangeException(
                        nameof(dimension),
                        dimension,
                        "The theory budget dimension is unsupported.");
            }
        });

        // Assert
        var failure = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(dimension, failure.Budget);
        Assert.Same(resolved, failure.EffectiveLimits);
        Assert.Same(execution, failure.ExecutionOwner);
        Assert.Equal(TimeSpan.FromTicks(20), failure.EffectiveLimits.MaxElapsedTime);
        Assert.Equal(2, failure.EffectiveLimits.MaxExaminedTransitions);
        Assert.Equal(4, failure.EffectiveLimits.MaxRetainedSearchStates);
        Assert.True(execution.IsEligibleBudgetStop(failure));
        Assert.Equal(0, execution.RetainedRecords);
    }
}
