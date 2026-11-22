namespace Doka.Graph.Tests;

/// <summary>Checks that online recovery facts supplement rather than replace the affected phase boundary.</summary>
public sealed class GraphOnlineFailureTests
{
    [Fact]
    public void AttachOnlineBoundary_OnlineFacts_PreservePhaseDispositionOriginalCleanupAndPriorSnapshots()
    {
        // Arrange
        var primary = new InvalidOperationException("Original native phase failure.");
        var originalCleanup = new InvalidOperationException("Original phase cleanup.");
        var recoveryCleanup = new InvalidOperationException("Independent online recovery.");
        GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            [originalCleanup]);

        var previous = GraphFailures.Inspect(primary)!;
        var online = new GraphOnlineRebuildFailure(
            GraphRebuildPhaseKind.Cleanup,
            GraphRebuildActivationState.ReplacementActive,
            GraphRecoveryRequirement.Required);

        // Act
        GraphFailures.AttachOnlineBoundary(primary, online, [recoveryCleanup], previous);
        var current = GraphFailures.Inspect(primary)!;

        // Assert
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, current.Disposition);
        Assert.Equal(new Exception[] { originalCleanup, recoveryCleanup }, current.CleanupFailures);
        Assert.Same(online, current.OnlineRebuild);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, current.OnlineRebuild!.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, current.OnlineRebuild.Recovery);
        Assert.Null(previous.OnlineRebuild);
        Assert.Same(originalCleanup, Assert.Single(previous.CleanupFailures));
    }

    [Fact]
    public void AttachOnlineBoundary_UnestablishedPhaseRollback_IsUnknownEvenWithKnownOnlineActivation()
    {
        // Arrange
        var primary = new OperationCanceledException();
        var online = new GraphOnlineRebuildFailure(
            GraphRebuildPhaseKind.Build,
            GraphRebuildActivationState.NoReplacementActive,
            GraphRecoveryRequirement.NotRequired);

        // Act
        GraphFailures.AttachOnlineBoundary(primary, online, []);
        var current = GraphFailures.Inspect(primary)!;

        // Assert
        Assert.Equal(GraphRollbackDisposition.Unknown, current.Disposition);
        Assert.Same(online, current.OnlineRebuild);
        Assert.Empty(current.CleanupFailures);
    }

    [Fact]
    public void AttachOnlineBoundary_ReusedHostException_DoesNotExportAnOldPhaseRollbackAsCurrentEvidence()
    {
        // Arrange
        var primary = new InvalidOperationException("A Host callback reuses its earlier exception.");
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.ScopeRolledBackHostUsable, []);
        var online = new GraphOnlineRebuildFailure(
            GraphRebuildPhaseKind.PrepareCapture,
            GraphRebuildActivationState.Unknown,
            GraphRecoveryRequirement.Unknown);

        // Act
        GraphFailures.AttachOnlineBoundary(primary, online, []);
        var current = GraphFailures.Inspect(primary)!;

        // Assert
        Assert.Equal(GraphRollbackDisposition.Unknown, current.Disposition);
        Assert.Same(online, current.OnlineRebuild);
        Assert.Empty(current.CleanupFailures);
    }
}
