namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionObservationsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(3L)]
    public void Retain_ObservedOwnership_IsIndependentOfOptionalBudgetMeasurement(
        long? limit
    )
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, limit);

        // Act
        execution.Retain(2, GraphRetainedRole.LabelPayload);
        execution.Retain(1, GraphRetainedRole.StateKeyEntry);
        var held = observations.Capture();
        var budgetHeld = execution.RetainedRecords;
        var budgetPeak = execution.PeakRetainedRecords;
        execution.Release(1, GraphRetainedRole.StateKeyEntry);
        execution.Release(2, GraphRetainedRole.LabelPayload);
        var final = observations.Capture();

        // Assert
        AssertLedger(held, 3, 3);
        Assert.Equal(
            2,
            held.Role(GraphRetainedRole.LabelPayload)
                .AtGlobalPeak);

        Assert.Equal(
            1,
            held.Role(GraphRetainedRole.StateKeyEntry)
                .AtGlobalPeak);

        Assert.Equal(
            limit is null
                ? null
                : 3L,
            budgetHeld);

        Assert.Equal(
            limit is null
                ? null
                : 3L,
            budgetPeak);

        AssertLedger(final, 0, 3);
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.Unclassified)
                .Acquired);

        Assert.Equal(
            limit is null
                ? null
                : 0L,
            execution.RetainedRecords);
    }

    [Fact]
    public void Retain_ZeroAndDeniedReservations_PublishNoPhantomRoleLifecycle()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 0);

        // Act
        execution.Retain(0, GraphRetainedRole.LabelPayload);
        execution.Release(0, GraphRetainedRole.LabelPayload);
        var denied = Record.Exception(() => execution.Retain(1, GraphRetainedRole.LabelPayload));
        var snapshot = observations.Capture();

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(denied);
        Assert.True(execution.IsOwnedBudgetFailure(budget));
        Assert.True(execution.IsEligibleBudgetStop(budget));
        AssertLedger(snapshot, 0, 0);
        Assert.Equal(0, snapshot.Acquired);
        Assert.Equal(0, snapshot.Released);
        Assert.Equal(0, snapshot.RecordingOperations);
    }

    [Fact]
    public void Retain_TheGlobalPeak_CopiesItsActualDecompositionInsteadOfAddingIndependentRolePeaks()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 4);

        // Act
        execution.Retain(3, GraphRetainedRole.LabelPayload);
        execution.Release(3, GraphRetainedRole.LabelPayload);
        execution.Retain(4, GraphRetainedRole.ProjectionRow);
        execution.Release(4, GraphRetainedRole.ProjectionRow);
        var snapshot = observations.Capture();

        // Assert
        AssertLedger(snapshot, 0, 4);
        Assert.Equal(
            3,
            snapshot.Role(GraphRetainedRole.LabelPayload)
                .Peak);

        Assert.Equal(
            4,
            snapshot.Role(GraphRetainedRole.ProjectionRow)
                .Peak);

        Assert.Equal(
            0,
            snapshot.Role(GraphRetainedRole.LabelPayload)
                .AtGlobalPeak);

        Assert.Equal(
            4,
            snapshot.Role(GraphRetainedRole.ProjectionRow)
                .AtGlobalPeak);

        Assert.Equal(7, snapshot.Acquired);
        Assert.Equal(7, snapshot.Released);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Retain_BadDiagnosticInputAndUnderflow_DoNotInventAQueryError(
        int fault
    )
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, 1);

        // Act
        var error = Record.Exception(() =>
        {
            var role = fault == 4
                ? (GraphRetainedRole)byte.MaxValue
                : GraphRetainedRole.LabelPayload;

            execution.Retain(1, role);

            switch (fault)
            {
                case 0:
                    observations.RecordWork((GraphObservationMetric)int.MaxValue);

                    break;
                case 1:
                    observations.RecordWork(GraphObservationMetric.LabelCommits, -1);

                    break;
                case 2:
                    observations.ChangeCapacity(GraphObservationStorage.ArenaSlots, 1, 0);

                    break;
            }

            execution.Release(
                1,
                fault == 3
                    ? GraphRetainedRole.StateKeyEntry
                    : role);
        });

        var snapshot = observations.Capture();

        // Assert
        Assert.Null(error);
        Assert.False(snapshot.IsValid);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(1, execution.PeakRetainedRecords);
    }
}
