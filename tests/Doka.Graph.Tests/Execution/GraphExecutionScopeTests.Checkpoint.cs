namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void Checkpoint_AbsentBudgets_DoNotReadTheClockOrPretendToMeasureUsage()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            GraphQueryOptions.Resolve(),
            timeProvider: new ForbiddenTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.Checkpoint(TestContext.Current.CancellationToken);
        scope.AcquireTransition();
        scope.AcquireTransition();
        scope.Retain(long.MaxValue);
        scope.Release(long.MaxValue);

        // Assert
        Assert.Null(scope.ExaminedTransitions);
        Assert.Null(scope.RetainedRecords);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Checkpoint_Cancellation_KeepsItsIdentityBeforeFurtherWorkOrAcquisition(
        int action
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 1,
                MaxRetainedSearchStates = 1,
            },
            cancellation.Token);

        cancellation.Cancel();

        // Act
        var error = Record.Exception(() =>
        {
            switch (action)
            {
                case 0:
                    scope.Checkpoint(TestContext.Current.CancellationToken);
                    break;
                case 1:
                    scope.AcquireTransition();
                    break;
                case 2:
                    scope.Retain(1);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(action));
            }
        });

        // Assert
        var failure = Assert.IsType<OperationCanceledException>(error);
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(0, scope.ExaminedTransitions);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public void Checkpoint_TimeBeforeScopeConstruction_DoesNotConsumeExecutionBudget()
    {
        // Arrange
        var clock = new ManualTimeProvider();
        var options = new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(10) };
        clock.Advance(500);

        // Act
        var scope = new GraphExecutionScope(
            options,
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        clock.Advance(9);
        var error = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.Null(error);
        Assert.Equal(1, clock.FrequencyReads);
        Assert.Equal(2, clock.TimestampReads);
    }
}
