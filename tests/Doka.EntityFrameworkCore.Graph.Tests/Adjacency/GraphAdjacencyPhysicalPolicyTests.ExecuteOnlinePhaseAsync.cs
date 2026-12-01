namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteOnlinePhaseAsync_Cleanup_PublishesRetirementBeforeEffectsAndAdvancesOneReceipt(
        bool complete
    )
    {
        // Arrange
        var probe = new OnlineProbe { Complete = complete };

        // Act
        await GraphAdjacencyMaintenance.ExecuteOnlinePhaseAsync(
            new OnlineRows(probe),
            Observation(GraphOnlineRebuildStage.Activated),
            GraphRebuildPhaseKind.Cleanup,
            CancellationToken.None);

        // Assert
        Assert.Equal(
            complete
                ? s_completeCleanup
                : s_partialCleanup,
            probe.Calls);
    }

    [Fact]
    public async Task ExecuteOnlinePhaseAsync_Abort_WithdrawsTargetBeforeDeletingAndPublishesOneReceipt()
    {
        // Arrange
        var probe = new OnlineProbe();

        // Act
        await GraphAdjacencyMaintenance.ExecuteOnlinePhaseAsync(
            new OnlineRows(probe),
            Observation(GraphOnlineRebuildStage.Capturing),
            GraphRebuildPhaseKind.Abort,
            CancellationToken.None);

        // Assert
        Assert.Equal(["Aborted", "delete-target", "revision:4"], probe.Calls);
    }

    [Fact]
    public async Task ExecuteOnlinePhaseAsync_FailedActivation_CannotAdvanceReceipt()
    {
        // Arrange
        var failure = new InvalidOperationException("activation barrier");
        var probe = new OnlineProbe { Failure = failure };

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.ExecuteOnlinePhaseAsync(
                new OnlineRows(probe),
                Observation(GraphOnlineRebuildStage.Built),
                GraphRebuildPhaseKind.Activate,
                CancellationToken.None));

        // Assert
        Assert.Same(failure, error);
        Assert.Equal(["activate"], probe.Calls);
    }

    [Fact]
    public async Task ExecuteOnlinePhaseAsync_ForeignOwnership_CannotPerformAnyPhaseEffect()
    {
        // Arrange
        var probe = new OnlineProbe();

        // Act
        var capturedException = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.ExecuteOnlinePhaseAsync(
                new OnlineRows(probe),
                Observation(GraphOnlineRebuildStage.Built) with { MatchesOperation = false },
                GraphRebuildPhaseKind.Activate,
                CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(capturedException);

        Assert.Empty(probe.Calls);
    }
}
