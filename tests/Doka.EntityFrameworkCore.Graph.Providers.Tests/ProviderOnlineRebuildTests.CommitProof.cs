namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>A rolled-back nonfinal batch must differ from the previous committed capturing tuple.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_NonfinalBuildRollback_DoesNotAuthorizeAnotherBuild(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        var phases = new List<GraphRebuildPhaseKind>();
        var builds = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    phases.Add(phase.Kind);

                    if (phase.Kind is not GraphRebuildPhaseKind.Build)
                    {
                        // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                        // resource is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        await ExecuteAsync(database, phase, callbackCancellationToken);

                        return;
                    }

                    if (++builds > 1)
                    {
                        throw new InvalidOperationException("A dependent build ran after an uncommitted batch.");
                    }

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await using var host = Context(database);
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken);

                    await phase.ExecuteAsync(Scope(host), callbackCancellationToken);
                    await transaction.RollbackAsync(callbackCancellationToken);
                },
                cancellationToken));

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(1, builds);
        Assert.Equal(
            new[] { GraphRebuildPhaseKind.PrepareCapture, GraphRebuildPhaseKind.Build, GraphRebuildPhaseKind.Abort },
            phases);

        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
        Assert.Equal(GraphRebuildActivationState.NoReplacementActive, status.Activation);
    }

    /// <summary>The actual foreign Host transaction must finish before recovery can acquire its barrier.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_UnfinishedForeignPhaseTransaction_IsRejectedWithoutSelfBlockingRecovery(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        OnlineContext? heldHost = null;
        IDbContextTransaction? heldTransaction = null;
        var phases = new List<GraphRebuildPhaseKind>();
        Exception? failure;
        bool remainedHostOwned;

        // Act
        try
        {
            failure = await Record.ExceptionAsync(() => Scope(caller)
                .Maintenance()
                .RebuildOnlineAsync(
                    async (phase, callbackCancellationToken) =>
                    {
                        phases.Add(phase.Kind);

                        if (heldTransaction is not null)
                        {
                            throw new InvalidOperationException(
                                "A dependent phase ran before the Host finished its work.");
                        }

                        if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                        {
                            // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                            // resource is disposed.
                            // ReSharper disable once AccessToDisposedClosure
                            await ExecuteAsync(database, phase, callbackCancellationToken);

                            return;
                        }

                        // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                        // resource is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        heldHost = Context(database);
                        heldTransaction = await heldHost.Database.BeginTransactionAsync(
                            phase.RequiredIsolation,
                            callbackCancellationToken);

                        await phase.ExecuteAsync(Scope(heldHost), callbackCancellationToken);
                    },
                    cancellationToken));

            remainedHostOwned = heldTransaction?.GetDbTransaction()
                .Connection is not null;
        }
        finally
        {
            if (heldTransaction is not null)
            {
                await heldTransaction.RollbackAsync(cancellationToken);
                await heldTransaction.DisposeAsync();
            }

            if (heldHost is not null)
            {
                await heldHost.DisposeAsync();
            }
        }

        var before = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var after = await Scope(caller)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, callbackCancellationToken) => ExecuteAsync(database, phase, callbackCancellationToken),
                cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.True(remainedHostOwned);
        Assert.Equal(new[] { GraphRebuildPhaseKind.PrepareCapture, GraphRebuildPhaseKind.Build }, phases);
        var online = Assert.IsType<GraphOnlineRebuildFailure>(
            GraphFailures.Inspect(failure)
                ?.OnlineRebuild);

        Assert.Equal(GraphRebuildActivationState.Unknown, online.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, online.Recovery);
        Assert.Equal(GraphRecoveryRequirement.Required, before.Recovery);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, after.Recovery);
    }
}
