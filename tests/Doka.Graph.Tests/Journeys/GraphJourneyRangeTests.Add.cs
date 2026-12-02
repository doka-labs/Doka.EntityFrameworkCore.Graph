namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyRangeTests
{
    [Fact]
    public void Add_AMinimumBoundarySummary_RetainsOneRealRecordAcrossUpdatesAndReleasesIt()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var boundaries = new GraphJourneyRangeObligations(execution);

        // Act
        boundaries.Add(new GraphJourneyPriority(9, 2), false);
        boundaries.Add(new GraphJourneyPriority(10, 1), true);
        boundaries.Add(new GraphJourneyPriority(9, 1), false);
        var retained = execution.RetainedRecords;
        var minimum = boundaries.Minimum;
        boundaries.Dispose();

        // Assert
        Assert.Equal(1, retained);
        Assert.Equal(new GraphJourneyPriority(9, 1), minimum);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
