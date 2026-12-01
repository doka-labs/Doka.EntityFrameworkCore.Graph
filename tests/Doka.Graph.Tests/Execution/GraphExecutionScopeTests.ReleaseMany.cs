namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void ReleaseMany_UnobservedGroupedCleanup_UsesTheOriginalSingleTotalAndRetainsTheExistingPrimary()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            TestContext.Current.CancellationToken);

        execution.Retain(3);
        var marker = new IOException("already failed");

        // Act
        ReadOnlySpan<GraphRetainedRelease> releases =
        [
            new(1, GraphRetainedRole.ProjectionBatch),
            new(2, GraphRetainedRole.ProjectionRow),
        ];

        var failure = GraphReadCleanup.ReleaseMany(execution, releases, marker);

        // Assert
        Assert.Same(marker, failure);
        Assert.Null(execution.Observations);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(3, execution.PeakRetainedRecords);
    }
}
