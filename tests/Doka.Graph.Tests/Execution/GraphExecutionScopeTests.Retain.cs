namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void Retain_RetainedAcquisition_FailsBeforeGrowingBeyondTheExactLimit()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.Retain(2);
        scope.Retain(1);
        var proofError = Record.Exception(scope.Checkpoint);
        var nextError = Record.Exception(() => scope.Retain(1));

        // Assert
        Assert.Null(proofError);
        Assert.Equal(3, scope.RetainedRecords);
        var failure = Assert.IsType<GraphBudgetExceededException>(nextError);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, failure.Budget);
        Assert.Equal(GraphStopReason.RetainedStateLimit, failure.StopReason);
    }

    [Fact]
    public void Retain_AZeroRecordLimit_AllowsNoNewRecord()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.Retain(0);
        var error = Record.Exception(() => scope.Retain(1));

        // Assert
        Assert.Equal(0, scope.RetainedRecords);
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);
    }

    [Fact]
    public void Retain_TheRecordScope_DoesNotWrapAtLongMaxValue()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = long.MaxValue },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.Retain(long.MaxValue);
        var error = Record.Exception(() => scope.Retain(1));

        // Assert
        Assert.Equal(long.MaxValue, scope.RetainedRecords);
        Assert.IsType<GraphBudgetExceededException>(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Retain_Cancellation_StillStopsAcquisitionWhenEveryBudgetIsAbsent(
        bool retaining
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var scope = new GraphExecutionScope(
            GraphQueryOptions.Resolve(),
            new ForbiddenTimeProvider(),
            observations: null,
            cancellationToken: cancellation.Token);

        cancellation.Cancel();

        // Act
        var error = Record.Exception(() =>
        {
            if (retaining)
            {
                scope.Retain(1);
            }
            else
            {
                scope.AcquireTransition();
            }
        });

        // Assert
        var failure = Assert.IsType<OperationCanceledException>(error);
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Null(scope.ExaminedTransitions);
        Assert.Null(scope.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Retain_ATimeOnlyBudget_StillStopsUnboundedCardinalAcquisition(
        bool retaining
    )
    {
        // Arrange
        var clock = new ManualTimeProvider();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        clock.Advance(10);

        // Act
        var error = Record.Exception(() =>
        {
            if (retaining)
            {
                scope.Retain(1);
            }
            else
            {
                scope.AcquireTransition();
            }
        });

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Null(scope.ExaminedTransitions);
        Assert.Null(scope.RetainedRecords);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(10L)]
    public void Retain_RetainedPeak_PreservesUnmeasuredAndMeasuredZeroWithoutTrackingTransitions(
        long? cap
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = cap,
                MaxExaminedTransitions = 3,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var initial = execution.PeakRetainedRecords;

        // Act
        execution.Retain(0);
        execution.AcquireTransition();
        execution.AcquireTransition();
        execution.AcquireTransition();

        // Assert
        Assert.Equal(
            cap is null
                ? null
                : 0L,
            initial);

        Assert.Equal(initial, execution.PeakRetainedRecords);
        Assert.Equal(
            cap is null
                ? null
                : 0L,
            execution.RetainedRecords);

        Assert.Equal(3, execution.ExaminedTransitions);
    }

    [Fact]
    public void Retain_UnmeasuredRetainedPeak_RemainsNullAcrossRepeatedExtremeAcquisitions()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions(),
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        execution.Retain(long.MaxValue);
        execution.Retain(long.MaxValue);
        execution.Release(long.MaxValue);
        execution.Release(long.MaxValue);

        // Assert
        Assert.Null(execution.RetainedRecords);
        Assert.Null(execution.PeakRetainedRecords);
    }

    [Fact]
    public void Retain_RetainedPeak_SupportsLongMaxValueWithoutAdditionOrResetOnRelease()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = long.MaxValue,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        execution.Retain(long.MaxValue);
        var denied = Record.Exception(() => execution.Retain(1));
        execution.Release(long.MaxValue);
        execution.Retain(0);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(denied);
        Assert.Equal(long.MaxValue, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Retain_CancellationOrTimeFailureBeforeAcquisition_CannotRaisePeakOrPreventRelease(
        bool elapsed
    )
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var clock = new ManualTimeProvider();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 5,
                MaxElapsedTime = elapsed
                    ? TimeSpan.FromTicks(1)
                    : null,
            },
            clock,
            observations: null,
            cancellationToken: cancellation.Token);

        execution.Retain(2);

        if (elapsed)
        {
            clock.Advance(1);
        }
        else
        {
            cancellation.Cancel();
        }

        // Act
        var error = Record.Exception(() => execution.Retain(3));
        var retained = execution.RetainedRecords;
        execution.Release(2);

        // Assert
        if (elapsed)
        {
            Assert.Equal(
                GraphBudgetKind.ElapsedTime,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }
        else
        {
            Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        }

        Assert.Equal(2, retained);
        Assert.Equal(2, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Retain_AnAbsentCollector_KeepsTheExistingCounterAndFailureAuthorityWithoutObservationStorage()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            TestContext.Current.CancellationToken);

        // Act
        execution.Retain(1, GraphRetainedRole.LabelPayload);
        var error = Record.Exception(() => execution.Retain(1, GraphRetainedRole.ProjectionRow));
        execution.Release(1, GraphRetainedRole.LabelPayload);

        // Assert
        Assert.Null(execution.Observations);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(1, execution.PeakRetainedRecords);
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.True(execution.IsOwnedBudgetFailure(budget));
        Assert.True(execution.IsEligibleBudgetStop(budget));
    }
}
