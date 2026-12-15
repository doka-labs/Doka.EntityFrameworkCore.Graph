namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyMaintenanceTests
{
    /// <summary>Verifies withdrawal retires orientations before owner and map.</summary>
    [Theory]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Complete,
        (int)GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost)]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Complete,
        (int)GraphAdjacencyWithdrawalIntent.PreparedAfterHost)]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Partial,
        (int)GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost)]
    [InlineData((int)GraphAdjacencyGenerationParticipation.Retiring, (int)GraphAdjacencyWithdrawalIntent.Retiring)]
    public async Task WithdrawOriginalAsync_Withdrawal_RetiresOrientationsBeforeOwnerAndMap(
        int participationValue,
        int intentValue
    )
    {
        // Arrange
        var participation = (GraphAdjacencyGenerationParticipation)participationValue;
        var intent = (GraphAdjacencyWithdrawalIntent)intentValue;
        var probe = new Probe();

        // Act
        await GraphAdjacencyMaintenance.WithdrawOriginalAsync<OriginalAdapter, int>(
            new OriginalAdapter(probe),
            participation,
            intent,
            CancellationToken.None);

        // Assert
        Assert.Equal(["before", "remove-arcs", "remove-owner", "remove-map"], probe.Calls);
    }

    /// <summary>Verifies complete before host coverage cannot silently lose its original.</summary>
    [Fact]
    public async Task WithdrawOriginalAsync_CompleteBeforeHostCoverage_CannotSilentlyLoseItsOriginal()
    {
        // Arrange
        var probe = new Probe { Present = false };

        // Act
        var error = await Record.ExceptionAsync(async ()
            => await GraphAdjacencyMaintenance.WithdrawOriginalAsync<OriginalAdapter, int>(
                new OriginalAdapter(probe),
                GraphAdjacencyGenerationParticipation.Complete,
                GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost,
                CancellationToken.None));

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(error)
                .Reason);

        Assert.Equal(["before"], probe.Calls);
    }

    /// <summary>Verifies qualified absence does not manufacture a withdrawal.</summary>
    [Theory]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Complete,
        (int)GraphAdjacencyWithdrawalIntent.PreparedAfterHost)]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Partial,
        (int)GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost)]
    [InlineData((int)GraphAdjacencyGenerationParticipation.Retiring, (int)GraphAdjacencyWithdrawalIntent.Retiring)]
    public async Task WithdrawOriginalAsync_QualifiedAbsence_DoesNotManufactureAWithdrawal(
        int participationValue,
        int intentValue
    )
    {
        // Arrange
        var participation = (GraphAdjacencyGenerationParticipation)participationValue;
        var intent = (GraphAdjacencyWithdrawalIntent)intentValue;
        var probe = new Probe { Present = false };

        // Act
        await GraphAdjacencyMaintenance.WithdrawOriginalAsync<OriginalAdapter, int>(
            new OriginalAdapter(probe),
            participation,
            intent,
            CancellationToken.None);

        // Assert
        Assert.Equal(["before"], probe.Calls);
    }

    /// <summary>Verifies withdrawal does not continue after a native failure.</summary>
    [Theory]
    [InlineData("before", 1)]
    [InlineData("remove-arcs", 2)]
    [InlineData("remove-owner", 3)]
    [InlineData("remove-map", 4)]
    public async Task WithdrawOriginalAsync_Withdrawal_DoesNotContinueAfterANativeFailure(
        string stage,
        int entered
    )
    {
        // Arrange
        var failure = new InvalidOperationException(stage);
        var probe = new Probe
        {
            FailureAt = stage,
            Failure = failure,
        };

        // Act
        var error = await Record.ExceptionAsync(async ()
            => await GraphAdjacencyMaintenance.WithdrawOriginalAsync<OriginalAdapter, int>(
                new OriginalAdapter(probe),
                GraphAdjacencyGenerationParticipation.Complete,
                GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost,
                CancellationToken.None));

        // Assert
        Assert.Same(failure, error);
        Assert.Equal(entered, probe.Calls.Count);
    }

    /// <summary>Verifies withdrawal intent cannot change generation authority.</summary>
    [Theory]
    [InlineData(
        (int)GraphAdjacencyGenerationParticipation.Retiring,
        (int)GraphAdjacencyWithdrawalIntent.PreparedAfterHost)]
    [InlineData((int)GraphAdjacencyGenerationParticipation.Complete, (int)GraphAdjacencyWithdrawalIntent.Retiring)]
    public async Task WithdrawOriginalAsync_WithdrawalIntent_CannotChangeGenerationAuthority(
        int participationValue,
        int intentValue
    )
    {
        // Arrange
        var participation = (GraphAdjacencyGenerationParticipation)participationValue;
        var intent = (GraphAdjacencyWithdrawalIntent)intentValue;
        var probe = new Probe();

        // Act
        var error = await Record.ExceptionAsync(async ()
            => await GraphAdjacencyMaintenance.WithdrawOriginalAsync<OriginalAdapter, int>(
                new OriginalAdapter(probe),
                participation,
                intent,
                CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(probe.Calls);
    }
}
