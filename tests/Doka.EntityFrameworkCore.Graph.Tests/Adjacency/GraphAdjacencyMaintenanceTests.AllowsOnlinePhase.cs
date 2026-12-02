namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyMaintenanceTests
{
    /// <summary>Verifies online phase consumes only its committed predecessor.</summary>
    [Theory]
    [InlineData((int)GraphOnlineRebuildStage.Capturing, (int)GraphRebuildPhaseKind.Build, true)]
    [InlineData((int)GraphOnlineRebuildStage.Built, (int)GraphRebuildPhaseKind.Build, false)]
    [InlineData((int)GraphOnlineRebuildStage.Capturing, (int)GraphRebuildPhaseKind.Activate, false)]
    [InlineData((int)GraphOnlineRebuildStage.Built, (int)GraphRebuildPhaseKind.Activate, true)]
    [InlineData((int)GraphOnlineRebuildStage.Activated, (int)GraphRebuildPhaseKind.Cleanup, true)]
    [InlineData((int)GraphOnlineRebuildStage.Cleaning, (int)GraphRebuildPhaseKind.Cleanup, true)]
    [InlineData((int)GraphOnlineRebuildStage.Built, (int)GraphRebuildPhaseKind.Cleanup, false)]
    [InlineData((int)GraphOnlineRebuildStage.Capturing, (int)GraphRebuildPhaseKind.Abort, true)]
    [InlineData((int)GraphOnlineRebuildStage.Built, (int)GraphRebuildPhaseKind.Abort, true)]
    [InlineData((int)GraphOnlineRebuildStage.Activated, (int)GraphRebuildPhaseKind.Abort, false)]
    [InlineData((int)GraphOnlineRebuildStage.Cleaned, (int)GraphRebuildPhaseKind.Cleanup, false)]
    [InlineData((int)GraphOnlineRebuildStage.Aborted, (int)GraphRebuildPhaseKind.Build, false)]
    public void AllowsOnlinePhase_OnlinePhase_ConsumesOnlyItsCommittedPredecessor(
        int stageValue,
        int phaseValue,
        bool expected
    )
    {
        // Arrange
        var stage = (GraphOnlineRebuildStage)stageValue;
        var replacement = stage is GraphOnlineRebuildStage.Activated
            or GraphOnlineRebuildStage.Cleaning
            or GraphOnlineRebuildStage.Cleaned;

        var target = stage is GraphOnlineRebuildStage.Capturing or GraphOnlineRebuildStage.Built;
        var state = new GraphOnlineRebuildObservation(
            true,
            2,
            1,
            stage,
            replacement
                ? 2UL
                : 1UL,
            target
                ? 2UL
                : null,
            new byte[32],
            1);

        // Act
        var allowed = GraphAdjacencyMaintenance.AllowsOnlinePhase(state, (GraphRebuildPhaseKind)phaseValue);

        // Assert
        Assert.Equal(expected, allowed);
    }

    /// <summary>Verifies online admission rejects foreign or incoherent ownership.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AllowsOnlinePhase_OnlineAdmission_RejectsForeignOrIncoherentOwnership(
        bool matches,
        bool coherent
    )
    {
        // Arrange
        var state = new GraphOnlineRebuildObservation(
            matches,
            2,
            1,
            GraphOnlineRebuildStage.Built,
            coherent
                ? 1UL
                : 2UL,
            2,
            new byte[32],
            1);

        // Act
        var allowed = GraphAdjacencyMaintenance.AllowsOnlinePhase(state, GraphRebuildPhaseKind.Activate);

        // Assert
        Assert.False(allowed);
    }
}
