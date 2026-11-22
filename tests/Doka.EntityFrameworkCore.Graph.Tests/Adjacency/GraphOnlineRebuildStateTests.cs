namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks coherent durable publication before granting any activation or recovery conclusion.</summary>
public sealed class GraphOnlineRebuildStateTests
{
    [Theory]
    [InlineData(
        1,
        1UL,
        2UL,
        1UL,
        true,
        GraphRebuildActivationState.NoReplacementActive,
        GraphRecoveryRequirement.Required)]
    [InlineData(
        2,
        1UL,
        2UL,
        2UL,
        true,
        GraphRebuildActivationState.NoReplacementActive,
        GraphRecoveryRequirement.Required)]
    [InlineData(
        3,
        2UL,
        null,
        3UL,
        true,
        GraphRebuildActivationState.ReplacementActive,
        GraphRecoveryRequirement.Required)]
    [InlineData(
        4,
        2UL,
        null,
        4UL,
        true,
        GraphRebuildActivationState.ReplacementActive,
        GraphRecoveryRequirement.NotRequired)]
    [InlineData(
        5,
        1UL,
        null,
        3UL,
        true,
        GraphRebuildActivationState.NoReplacementActive,
        GraphRecoveryRequirement.NotRequired)]
    [InlineData(
        6,
        2UL,
        null,
        5UL,
        true,
        GraphRebuildActivationState.ReplacementActive,
        GraphRecoveryRequirement.Required)]
    [InlineData(
        1,
        2UL,
        2UL,
        1UL,
        true,
        GraphRebuildActivationState.Unknown,
        GraphRecoveryRequirement.Unknown)]
    [InlineData(
        4,
        1UL,
        null,
        4UL,
        true,
        GraphRebuildActivationState.Unknown,
        GraphRecoveryRequirement.Unknown)]
    [InlineData(
        5,
        2UL,
        null,
        3UL,
        true,
        GraphRebuildActivationState.Unknown,
        GraphRecoveryRequirement.Unknown)]
    [InlineData(
        6,
        1UL,
        null,
        5UL,
        true,
        GraphRebuildActivationState.Unknown,
        GraphRecoveryRequirement.Unknown)]
    [InlineData(
        6,
        2UL,
        2UL,
        5UL,
        true,
        GraphRebuildActivationState.Unknown,
        GraphRecoveryRequirement.Unknown)]
    [InlineData(
        7,
        2UL,
        null,
        5UL,
        true,
        GraphRebuildActivationState.Unknown,
        GraphRecoveryRequirement.Unknown)]
    [InlineData(
        0,
        1UL,
        2UL,
        1UL,
        true,
        GraphRebuildActivationState.Unknown,
        GraphRecoveryRequirement.Unknown)]
    [InlineData(
        1,
        1UL,
        2UL,
        0UL,
        true,
        GraphRebuildActivationState.Unknown,
        GraphRecoveryRequirement.Unknown)]
    [InlineData(
        1,
        1UL,
        2UL,
        1UL,
        false,
        GraphRebuildActivationState.Unknown,
        GraphRecoveryRequirement.Unknown)]
    public void GraphOnlineRebuildState_RecoveryFacts_RequireTheCompleteCoherentStageTuple(
        byte stage,
        ulong active,
        ulong? target,
        ulong revision,
        bool tokenPresent,
        GraphRebuildActivationState activation,
        GraphRecoveryRequirement recovery
    )
    {
        // Arrange
        var observed = new GraphOnlineRebuildObservation(
            true,
            2,
            1,
            (GraphOnlineRebuildStage)stage,
            active,
            target,
            tokenPresent
                ? new byte[32]
                : null,
            revision);

        // Act
        var actualActivation = observed.Activation;
        var actualRecovery = observed.Recovery;

        // Assert
        Assert.Equal(activation, actualActivation);
        Assert.Equal(recovery, actualRecovery);
    }

    [Fact]
    public void GraphOnlineRebuildState_NoOwnedJob_IsDistinctFromAnUnobservableOrMalformedOwnedJob()
    {
        // Arrange
        var absent = new GraphOnlineRebuildObservation(true, 0, 0, GraphOnlineRebuildStage.Cleaned, 1, null);
        var unknown = default(GraphOnlineRebuildObservation);

        // Act
        var absentRecovery = absent.Recovery;
        var unknownRecovery = unknown.Recovery;

        // Assert
        Assert.Equal(GraphRecoveryRequirement.NotRequired, absentRecovery);
        Assert.Equal(GraphRebuildActivationState.NoReplacementActive, absent.Activation);
        Assert.Equal(GraphRecoveryRequirement.Unknown, unknownRecovery);
        Assert.Equal(GraphRebuildActivationState.Unknown, unknown.Activation);
    }
}
