namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void Release_ReleasedRecordCapacity_CanBeReusedWithoutResettingTheScope()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 5 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.Retain(5);

        // Act
        scope.Release(3);
        scope.Retain(3);
        var error = Record.Exception(() => scope.Retain(1));

        // Assert
        Assert.Equal(5, scope.RetainedRecords);
        Assert.IsType<GraphBudgetExceededException>(error);
    }

    [Fact]
    public void Release_ReleasedRecords_RestoreOnlyTheRetainedCapacityObservation()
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
        scope.Release(2);

        // Assert
        Assert.Equal(9, scope.RemainingRetainedRecords);
        Assert.Equal(4, scope.RemainingTransitions);
        Assert.Equal(1, scope.ExaminedTransitions);
        Assert.Equal(1, scope.RetainedRecords);
    }

    [Fact]
    public void Release_ReleasingMoreRecordsThanOwned_IsRejectedWithoutUnderflow()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.Retain(2);

        // Act
        var error = Record.Exception(() => scope.Release(3));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(2, scope.RetainedRecords);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Release_NegativeRecordCounts_AreRejectedEvenWhenUnbounded(
        bool bounded,
        bool releasing
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = bounded
                    ? 10
                    : null,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var error = Record.Exception(() =>
        {
            if (releasing)
            {
                scope.Release(-1);
            }
            else
            {
                scope.Retain(-1);
            }
        });

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(
            bounded
                ? 0L
                : null,
            scope.RetainedRecords);
    }

    [Fact]
    public void Release_RetainedPeak_IsMonotonicAcrossReleaseReuseAndDeniedAcquisition()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 6 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(2);
        var first = execution.PeakRetainedRecords;
        execution.Retain(3);
        var second = execution.PeakRetainedRecords;

        // Act
        execution.Release(4);
        var afterRelease = execution.PeakRetainedRecords;
        execution.Retain(5);
        var largest = execution.PeakRetainedRecords;
        execution.Release(6);
        execution.Retain(1);
        execution.Release(1);
        var denied = Record.Exception(() => execution.Retain(7));

        // Assert
        Assert.Equal(2, first);
        Assert.Equal(5, second);
        Assert.Equal(5, afterRelease);
        Assert.Equal(6, largest);
        Assert.IsType<GraphBudgetExceededException>(denied);
        Assert.Equal(6, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
