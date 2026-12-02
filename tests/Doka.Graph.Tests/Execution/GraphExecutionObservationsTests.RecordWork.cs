namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionObservationsTests
{
    [Fact]
    public void RecordWork_WorkAndUnmeasuredLifecycleOverflow_InvalidateObservationWithoutCreatingAnEnforcedBudget()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, null);

        // Act
        var error = Record.Exception(() =>
        {
            observations.RecordWork(GraphObservationMetric.LabelCommits, long.MaxValue);
            observations.RecordWork(GraphObservationMetric.LabelCommits);
            execution.Retain(long.MaxValue, GraphRetainedRole.LabelPayload);
            execution.Release(long.MaxValue, GraphRetainedRole.LabelPayload);
            execution.Retain(1, GraphRetainedRole.LabelPayload);
            execution.Release(1, GraphRetainedRole.LabelPayload);
        });

        var snapshot = observations.Capture();

        // Assert
        Assert.Null(error);
        Assert.False(snapshot.IsValid);
        Assert.NotEqual(
            GraphObservationInvalidity.None,
            snapshot.Invalidity & GraphObservationInvalidity.ArithmeticOverflow);

        Assert.Equal(long.MaxValue, snapshot.Work(GraphObservationMetric.LabelCommits));
        Assert.Null(execution.RetainedRecords);
        Assert.Null(execution.PeakRetainedRecords);
    }
}
