namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void GraphExecutionScope_AZeroTransitionLimit_FailsBeforeTheFirstExamination()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var error = Record.Exception(scope.AcquireTransition);

        // Assert
        Assert.Equal(0, scope.ExaminedTransitions);
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);
    }

    [Fact]
    public void GraphExecutionScope_RemainingScopeCapacity_DoesNotReserveOrRefundRecords()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 5,
                MaxRetainedSearchStates = 10,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.AcquireTransition();
        scope.Retain(3);

        // Act
        var transitions = scope.RemainingTransitions;
        var records = scope.RemainingRetainedRecords;

        // Assert
        Assert.Equal(4, transitions);
        Assert.Equal(7, records);
        Assert.Equal(1, scope.ExaminedTransitions);
        Assert.Equal(3, scope.RetainedRecords);
    }

    [Theory]
    [MemberData(nameof(ElapsedCases))]
    public void GraphExecutionScope_ElapsedLimits_UseExactTimestampRatiosWithoutOverflowOrRounding(
        long frequency,
        long elapsedUnits,
        long limitTicks,
        bool expired
    )
    {
        // Arrange
        var clock = new ManualTimeProvider(frequency);
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(limitTicks),
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        clock.Advance(elapsedUnits);

        // Act
        var error = Record.Exception(scope.Checkpoint);

        // Assert
        if (expired)
        {
            var failure = Assert.IsType<GraphBudgetExceededException>(error);
            Assert.Equal(GraphBudgetKind.ElapsedTime, failure.Budget);
            Assert.Equal(GraphStopReason.ElapsedTimeLimit, failure.StopReason);
        }
        else
        {
            Assert.Null(error);
        }
    }
}
