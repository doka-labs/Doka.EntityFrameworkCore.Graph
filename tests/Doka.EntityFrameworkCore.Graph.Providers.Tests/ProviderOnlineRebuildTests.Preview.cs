namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>The online preview exposes missing active coverage; a paused rebuild can initialize it.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task PlanRebuildAsync_OnlinePreview_BlocksMissingActiveCoverageWhilePausedInitializationRemainsReady(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = Context(database);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var online = await Scope(host)
            .Maintenance()
            .PlanRebuildAsync(GraphRebuildMode.Online, cancellationToken);

        var paused = await Scope(host)
            .Maintenance()
            .PlanRebuildAsync(GraphRebuildMode.WritePaused, cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildReadiness.Blocked, online.Readiness);
        Assert.Contains(online.Blockers, issue => issue.Code is GraphValidationCode.DerivedState);
        Assert.Equal(GraphRebuildReadiness.Ready, paused.Readiness);
    }

    /// <summary>Committed activation with required cleanup is a visible blocker for another online rebuild.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task PlanRebuildAsync_OnlinePreview_BlocksAReplacementStillRequiringCleanup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        _ = await Record.ExceptionAsync(() => Scope(host)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        throw new InvalidOperationException("Leave actual committed activation awaiting cleanup.");
                    }

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await ExecuteAsync(database, phase, callbackCancellationToken);
                },
                cancellationToken));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var online = await Scope(host)
            .Maintenance()
            .PlanRebuildAsync(GraphRebuildMode.Online, cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildReadiness.Blocked, online.Readiness);
        Assert.Contains(online.Blockers, issue => issue.Code is GraphValidationCode.HostPrerequisite);
    }

    /// <summary>Current exact active coverage with no pending ownership qualifies a read-only online preview.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task PlanRebuildAsync_OnlinePreview_IsReadyForCompleteCurrentCoverageWithNoPendingRecovery(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var online = await Scope(host)
            .Maintenance()
            .PlanRebuildAsync(GraphRebuildMode.Online, cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildReadiness.Ready, online.Readiness);
        Assert.Empty(online.Blockers);
    }
}
