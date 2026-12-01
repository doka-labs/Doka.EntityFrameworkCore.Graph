namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphOnlineRebuildTests
{
    /// <summary>Preserves independent phase, activation and recovery outcomes for real native failures.</summary>
    [Theory]
    [MemberData(nameof(FailureCases))]
    public async Task FailureAsync_NativeFailureFamilies_KeepCommitActivationAndRecoverySeparate(
        string target,
        bool named,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, false, cancellationToken);

        // Act
        var result = named
            ? await FailureAsync(database, NamedScope, scenario, cancellationToken)
            : await FailureAsync(database, SimpleScope, scenario, cancellationToken);

        _output.WriteLine(
            "ONLINE_REBUILD_NATIVE_FAILURE "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Named = named,
                    Scenario = scenario,
                    result.Phases,
                    result.Boundary,
                    BeforeRecovery = result.Before,
                    AfterRecovery = result.After,
                }));

        // Assert
        Assert.NotNull(result.Failure);
        Assert.NotNull(result.Boundary);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, result.After.Recovery);
        Assert.Equal(0, database.Probe.OpenReaders);

        switch (scenario)
        {
            case "no-commit":
            case "not-executed":
                Assert.IsType<InvalidOperationException>(result.Failure);
                Assert.Equal([GraphRebuildPhaseKind.PrepareCapture], result.Phases);
                Assert.Equal(GraphRebuildActivationState.NoReplacementActive, result.After.Activation);
                break;
            case "wrong-bind":
            case "swallowed-failure":
                Assert.Same(result.Caught, result.Failure);
                Assert.Equal([GraphRebuildPhaseKind.PrepareCapture], result.Phases);
                Assert.Equal(GraphRebuildPhaseKind.PrepareCapture, result.Boundary.FailedPhase);
                break;
            case "cancel":
                Assert.IsType<OperationCanceledException>(result.Failure, exactMatch: false);
                Assert.Contains(GraphRebuildPhaseKind.Abort, result.Phases);
                Assert.False(result.AbortWasCanceled);
                Assert.Equal(GraphRebuildActivationState.NoReplacementActive, result.After.Activation);
                break;
            case "cleanup-failure":
                Assert.Same(result.Expected, result.Failure);
                Assert.Equal(GraphRebuildActivationState.ReplacementActive, result.Boundary.Activation);
                Assert.Equal(GraphRecoveryRequirement.Required, result.Boundary.Recovery);
                Assert.Equal(GraphRebuildPhaseKind.Cleanup, result.Before.RequiredPhase);
                Assert.Equal(GraphRebuildActivationState.ReplacementActive, result.After.Activation);
                break;
            case "unknown-observation":
                Assert.Same(result.Expected, result.Failure);
                Assert.True(result.ObservationFaults > 0);
                Assert.Equal(GraphRebuildActivationState.Unknown, result.Boundary.Activation);
                Assert.Equal(GraphRecoveryRequirement.Unknown, result.Boundary.Recovery);
                Assert.DoesNotContain(GraphRebuildPhaseKind.Cleanup, result.Phases);
                Assert.DoesNotContain(GraphRebuildPhaseKind.Abort, result.Phases);
                Assert.Equal(GraphRebuildPhaseKind.Cleanup, result.Before.RequiredPhase);
                Assert.Equal(GraphRebuildActivationState.ReplacementActive, result.After.Activation);
                break;
            case "lost-invocation":
                Assert.Same(result.Expected, result.Failure);
                Assert.Equal(GraphRebuildActivationState.NoReplacementActive, result.Before.Activation);
                Assert.Equal(GraphRebuildPhaseKind.Abort, result.Before.RequiredPhase);
                Assert.Equal(GraphRecoveryRequirement.Required, result.Before.Recovery);
                Assert.Equal(GraphRebuildActivationState.NoReplacementActive, result.After.Activation);
                break;
            default:
                throw new InvalidOperationException("Unknown native online acceptance scenario.");
        }
    }
}
