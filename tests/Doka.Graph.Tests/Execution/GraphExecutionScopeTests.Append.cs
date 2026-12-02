namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void Append_WholeScopePeak_IncludesARealBatchThatWasCreatedAndDisposedBetweenObservations()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var before = execution.RetainedRecords;

        // Act
        using (var batch = new GraphJourneyWindowBatch(execution, 2))
        {
            batch.Append(0, 1);
            batch.Append(2, 3);
        }

        // Assert
        Assert.Equal(0, before);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(3, execution.PeakRetainedRecords);
    }

    [Fact]
    public void Append_WholeScopePeak_IncludesTheActualPendingProjectionBeforeFailedConstructionCompensatesIt()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphJourneyWindowBatch(execution, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(2, 1));
        var afterCompensation = execution.RetainedRecords;
        batch.Dispose();

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.Equal(1, afterCompensation);
        Assert.Equal(2, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
