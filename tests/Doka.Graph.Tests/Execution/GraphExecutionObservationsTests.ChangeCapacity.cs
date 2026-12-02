namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionObservationsTests
{
    [Fact]
    public void ChangeCapacity_FixedStorage_ReportsCapacitySlotsWorkCountsAndSignedEncodingBytesAsSeparateUnits()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 0);
        var positive = new BigInteger(128);
        var negative = new BigInteger(-129);

        // Act
        observations.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 0, 8);
        observations.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 0, 4);
        observations.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 8, 16);
        observations.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 16, 0);
        observations.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 4, 0);
        observations.RecordWork(GraphObservationMetric.ProjectionRowsCopied, 3);
        observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in positive);
        observations.ObserveMagnitude(GraphObservationNumeric.TemporalBound, in negative);
        var snapshot = observations.Capture();

        // Assert
        AssertLedger(snapshot, 0, 0);
        var capacity = snapshot.Capacity(GraphObservationStorage.ProjectionSlots);
        Assert.Equal(0, capacity.Current);
        Assert.Equal(20, capacity.Peak);
        Assert.Equal(20, capacity.AddedSlots);
        Assert.Equal(20, capacity.WithdrawnSlots);
        Assert.Equal(3, capacity.Growths);
        Assert.Equal(3, snapshot.Work(GraphObservationMetric.ProjectionRowsCopied));
        Assert.Equal(
            2,
            snapshot.Magnitude(GraphObservationNumeric.TemporalBound)
                .Observations);

        Assert.Equal(
            2,
            snapshot.Magnitude(GraphObservationNumeric.TemporalBound)
                .MaximumSignedBytes);

        Assert.Equal(5, GraphExecutionObservations.FixedArrayCount);
        Assert.Equal(
            (int)GraphRetainedRole.Count * 5
            + (int)GraphObservationMetric.Count
            + (int)GraphObservationStorage.Count * 5
            + (int)GraphObservationNumeric.Count * 2,
            GraphExecutionObservations.FixedLongSlots);

        Assert.Equal(0, execution.RetainedRecords);
    }
}
