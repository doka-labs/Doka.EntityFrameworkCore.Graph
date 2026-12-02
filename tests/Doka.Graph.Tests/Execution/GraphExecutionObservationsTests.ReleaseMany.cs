namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionObservationsTests
{
    [Fact]
    public void ReleaseMany_Grouped_ReleasePublishesOneActualTotalWithBothRolesAndNoAcquisitionChurn()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 3);
        execution.Retain(1, GraphRetainedRole.ProjectionBatch);
        execution.Retain(2, GraphRetainedRole.ProjectionRow);

        // Act
        ReadOnlySpan<GraphRetainedRelease> releases =
        [
            new(1, GraphRetainedRole.ProjectionBatch),
            new(2, GraphRetainedRole.ProjectionRow),
        ];

        var cleanup = GraphReadCleanup.ReleaseMany(execution, releases, null);
        var snapshot = observations.Capture();

        // Assert
        Assert.Null(cleanup);
        AssertLedger(snapshot, 0, 3);
        Assert.Equal(3, snapshot.RecordingOperations);
        Assert.Equal(
            1,
            snapshot.Role(GraphRetainedRole.ProjectionBatch)
                .Released);

        Assert.Equal(
            2,
            snapshot.Role(GraphRetainedRole.ProjectionRow)
                .Released);

        Assert.Equal(3, snapshot.Acquired);
        Assert.Equal(3, snapshot.Released);
    }

    [Fact]
    public void ReleaseMany_AFailedRealGrouped_ReleaseKeepsThePrimaryAndPublishesNoPartialRoleRelease()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 1);
        execution.Retain(1, GraphRetainedRole.LabelPayload);
        var primary = new IOException("original operation");

        // Act
        ReadOnlySpan<GraphRetainedRelease> releases =
        [
            new(1, GraphRetainedRole.LabelPayload),
            new(1, GraphRetainedRole.StateKeyEntry),
        ];

        var error = GraphReadCleanup.ReleaseMany(execution, releases, primary);
        var unchanged = observations.Capture();
        execution.Release(1, GraphRetainedRole.LabelPayload);
        var final = observations.Capture();

        // Assert
        var errors = Assert.IsType<AggregateException>(error)
            .InnerExceptions;

        Assert.Same(primary, errors[0]);
        Assert.IsType<InvalidOperationException>(errors[1]);
        AssertLedger(unchanged, 1, 1);
        Assert.Equal(0, unchanged.Released);
        AssertLedger(final, 0, 1);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
