namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>The online preview exposes missing active coverage; a paused rebuild can initialize it.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task OnlinePreviewBlocksMissingActiveCoverageWhilePausedInitializationRemainsReady(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = Context(database);
        await host.Database.EnsureCreatedAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        // Act
        var online = await Scope(host)
            .Maintenance()
            .PlanRebuildAsync(GraphRebuildMode.Online, token);

        var paused = await Scope(host)
            .Maintenance()
            .PlanRebuildAsync(GraphRebuildMode.WritePaused, token);

        // Assert
        Assert.Equal(GraphRebuildReadiness.Blocked, online.Readiness);
        Assert.Contains(online.Blockers, issue => issue.Code is GraphValidationCode.DerivedState);
        Assert.Equal(GraphRebuildReadiness.Ready, paused.Readiness);
    }

    /// <summary>Committed activation with required cleanup is a visible blocker for another online rebuild.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task OnlinePreviewBlocksAReplacementStillRequiringCleanup(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var host = Context(database);
        _ = await Record.ExceptionAsync(() => Scope(host)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        throw new InvalidOperationException("Leave actual committed activation awaiting cleanup.");
                    }

                    await ExecuteAsync(database, phase, cancellation);
                },
                token));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        // Act
        var online = await Scope(host)
            .Maintenance()
            .PlanRebuildAsync(GraphRebuildMode.Online, token);

        // Assert
        Assert.Equal(GraphRebuildReadiness.Blocked, online.Readiness);
        Assert.Contains(online.Blockers, issue => issue.Code is GraphValidationCode.HostPrerequisite);
    }

    /// <summary>Current exact active coverage with no pending ownership qualifies a read-only online preview.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task OnlinePreviewIsReadyForCompleteCurrentCoverageWithNoPendingRecovery(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        // Act
        var online = await Scope(host)
            .Maintenance()
            .PlanRebuildAsync(GraphRebuildMode.Online, token);

        // Assert
        Assert.Equal(GraphRebuildReadiness.Ready, online.Readiness);
        Assert.Empty(online.Blockers);
    }
}
