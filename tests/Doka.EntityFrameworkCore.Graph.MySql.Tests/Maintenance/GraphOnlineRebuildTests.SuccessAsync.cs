namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphOnlineRebuildTests
{
    /// <summary>Protects the old active graph while multiple committed batches capture actual writer changes.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task SuccessAsync_CommittedOnline_RebuildPreservesLiveReadsAndGraphAndHostWriters(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, true, cancellationToken);

        // Act
        var result = named
            ? await SuccessAsync(database, NamedScope, true, cancellationToken)
            : await SuccessAsync(database, SimpleScope, false, cancellationToken);

        _output.WriteLine(
            "ONLINE_REBUILD_NATIVE "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Layout = layout,
                    Named = named,
                    Result = result,
                }));

        // Assert
        Assert.Equal(GraphRebuildMode.Online, result.Mode);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, result.Status.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, result.Status.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.PrepareCapture, result.Phases[0]);
        Assert.True(result.Phases.Count(phase => phase is GraphRebuildPhaseKind.Build) >= 2);
        var activation = Array.IndexOf(result.Phases, GraphRebuildPhaseKind.Activate);
        Assert.True(activation >= 0);
        Assert.NotEmpty(result.Phases.Skip(activation + 1));
        Assert.All(result.Phases.Skip(activation + 1), phase => Assert.Equal(GraphRebuildPhaseKind.Cleanup, phase));
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, result.Phases[^1]);
        Assert.True(result.ReadAfterCapture);
        Assert.True(result.ReadAfterHostChange);
        Assert.Equal(GraphRemoveOutcome.Removed, result.Removal);
        Assert.Equal(2, result.HostSaved);
        Assert.True(result.Valid);
        Assert.False(result.OldPairReachable);
        Assert.True(result.NewPairReachable);
        Assert.Equal(1, result.NewPathHops);
        Assert.False(result.RemovedOriginalPresent);
        Assert.Equal("lonely", result.ChangedTarget);
        Assert.Equal(0L, result.TargetGenerationCount);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
