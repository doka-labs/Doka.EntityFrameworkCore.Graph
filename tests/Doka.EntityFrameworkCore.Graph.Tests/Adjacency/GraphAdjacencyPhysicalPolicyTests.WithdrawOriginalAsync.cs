namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    [Theory]
    [InlineData((int)GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost, 1, false)]
    [InlineData((int)GraphAdjacencyWithdrawalIntent.PreparedAfterHost, 0, true)]
    [InlineData((int)GraphAdjacencyWithdrawalIntent.Retiring, 0, true)]
    public async Task WithdrawOriginalAsync_OnlyBeforeHostWithdrawal_RequiresExactOrientationCount(
        int intentValue,
        int removed,
        bool accepted
    )
    {
        // Arrange
        var intent = (GraphAdjacencyWithdrawalIntent)intentValue;
        var probe = new WithdrawalProbe { Removed = removed };

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.WithdrawOriginalAsync<WithdrawalRows, int>(
                new WithdrawalRows(probe),
                intent is GraphAdjacencyWithdrawalIntent.Retiring
                    ? GraphAdjacencyGenerationParticipation.Retiring
                    : GraphAdjacencyGenerationParticipation.Complete,
                intent,
                CancellationToken.None));

        // Assert
        Assert.Equal(accepted, error is null);
        Assert.Equal(!accepted, probe.Deleted.Count == 1);
        Assert.Equal(intent is GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost, probe.ProvedBefore);
    }

    [Fact]
    public async Task WithdrawOriginalAsync_RetainedOwnerReference_PreventsCompactMapDeletion()
    {
        // Arrange
        var probe = new WithdrawalProbe { Referenced = true };

        // Act
        await GraphAdjacencyMaintenance.WithdrawOriginalAsync<WithdrawalRows, int>(
            new WithdrawalRows(probe),
            GraphAdjacencyGenerationParticipation.Complete,
            GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost,
            CancellationToken.None);

        // Assert
        Assert.Equal([GraphAdjacencyTableRole.MultiArc, GraphAdjacencyTableRole.MultiOwner], probe.Deleted);
    }

    [Theory]
    [InlineData((int)GraphAdjacencyEffectProof.Unproven)]
    [InlineData(99)]
    public async Task WithdrawOriginalAsync_UnprovedAbsence_StopsDependentRetirement(
        int proofValue
    )
    {
        // Arrange
        var probe = new WithdrawalProbe { Proof = (GraphAdjacencyEffectProof)proofValue };

        // Act
        var capturedException = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.WithdrawOriginalAsync<WithdrawalRows, int>(
                new WithdrawalRows(probe),
                GraphAdjacencyGenerationParticipation.Complete,
                GraphAdjacencyWithdrawalIntent.PreparedAfterHost,
                CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(capturedException);

        Assert.Equal([GraphAdjacencyTableRole.MultiArc], probe.Deleted);
    }
}
