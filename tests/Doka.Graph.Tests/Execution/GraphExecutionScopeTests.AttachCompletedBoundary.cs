namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Fact]
    public void AttachCompletedBoundary_BoundaryMetadata_CannotEraseOwnedBudgetCleanupOrigin()
    {
        // Arrange
        var captured = CaptureActualBudgetFailure(GraphBudgetKind.RetainedSearchStates);
        var limits = captured.Failure.EffectiveLimits;
        captured.Failure.MarkCleanupOrigin();

        // Act
        GraphFailures.AttachCompletedBoundary(
            captured.Failure,
            GraphRollbackDisposition.Unknown,
            Array.Empty<Exception>());

        var owned = captured.Execution.IsOwnedBudgetFailure(captured.Failure);
        var eligible = captured.Execution.IsEligibleBudgetStop(captured.Failure);

        // Assert
        Assert.True(owned);
        Assert.False(eligible);
        Assert.True(captured.Failure.HasCleanupOrigin);
        Assert.Same(captured.Execution, captured.Failure.ExecutionOwner);
        Assert.Same(limits, captured.Failure.EffectiveLimits);
        Assert.Equal(GraphRollbackDisposition.Unknown, GraphFailures.Inspect(captured.Failure)!.Disposition);
    }
}
