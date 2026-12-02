namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionObservationsTests
{
    [Fact]
    public void Capture_Captured_ReportsRemainIndependentAfterMoreEventsAndCollectorReuseInvalidatesOnlyMeasurement()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var first = Scope(observations, 2);
        first.Retain(1, GraphRetainedRole.LabelPayload);

        // Act
        var earlier = observations.Capture();
        first.Release(1, GraphRetainedRole.LabelPayload);
        var second = Scope(observations, 2);
        var error = Record.Exception(() =>
        {
            second.Retain(1, GraphRetainedRole.ProjectionRow);
            second.Release(1, GraphRetainedRole.ProjectionRow);
        });

        var later = observations.Capture();

        // Assert
        AssertLedger(earlier, 1, 1);
        Assert.Equal(
            0,
            earlier.Role(GraphRetainedRole.ProjectionRow)
                .Acquired);

        Assert.Null(error);
        Assert.False(later.IsValid);
        Assert.NotEqual(
            GraphObservationInvalidity.None,
            later.Invalidity & GraphObservationInvalidity.CollectorReused);

        Assert.Equal(0, first.RetainedRecords);
        Assert.Equal(0, second.RetainedRecords);
        Assert.Equal(1, earlier.ObservedRetained);
    }
}
