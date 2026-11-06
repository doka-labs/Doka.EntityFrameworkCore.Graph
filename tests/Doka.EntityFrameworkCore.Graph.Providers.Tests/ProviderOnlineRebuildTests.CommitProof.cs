namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>A rolled-back nonfinal batch must differ from the previous committed capturing tuple.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task NonfinalBuildRollbackDoesNotAuthorizeAnotherBuild(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        var phases = new List<GraphRebuildPhaseKind>();
        var builds = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    phases.Add(phase.Kind);

                    if (phase.Kind is not GraphRebuildPhaseKind.Build)
                    {
                        await ExecuteAsync(database, phase, cancellation);

                        return;
                    }

                    if (++builds > 1)
                    {
                        throw new InvalidOperationException("A dependent build ran after an uncommitted batch.");
                    }

                    await using var host = Context(database);
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        cancellation);

                    await phase.ExecuteAsync(Scope(host), cancellation);
                    await transaction.RollbackAsync(cancellation);
                },
                token));

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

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
    public async Task UnfinishedForeignPhaseTransactionIsRejectedWithoutSelfBlockingRecovery(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        OnlineContext? heldHost = null;
        IDbContextTransaction? heldTransaction = null;
        var phases = new List<GraphRebuildPhaseKind>();
        Exception? failure;
        var remainedHostOwned = false;

        // Act
        try
        {
            failure = await Record.ExceptionAsync(() => Scope(caller)
                .Maintenance()
                .RebuildOnlineAsync(
                    async (phase, cancellation) =>
                    {
                        phases.Add(phase.Kind);

                        if (heldTransaction is not null)
                        {
                            throw new InvalidOperationException(
                                "A dependent phase ran before the Host finished its work.");
                        }

                        if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                        {
                            await ExecuteAsync(database, phase, cancellation);

                            return;
                        }

                        heldHost = Context(database);
                        heldTransaction = await heldHost.Database.BeginTransactionAsync(
                            phase.RequiredIsolation,
                            cancellation);

                        await phase.ExecuteAsync(Scope(heldHost), cancellation);
                    },
                    token));

            remainedHostOwned = heldTransaction?.GetDbTransaction()
                .Connection is not null;
        }
        finally
        {
            if (heldTransaction is not null)
            {
                await heldTransaction.RollbackAsync(token);
                await heldTransaction.DisposeAsync();
            }

            if (heldHost is not null)
            {
                await heldHost.DisposeAsync();
            }
        }

        var before = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        var after = await Scope(caller)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, cancellation) => ExecuteAsync(database, phase, cancellation),
                token);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.True(remainedHostOwned);
        Assert.Equal(new[] { GraphRebuildPhaseKind.PrepareCapture, GraphRebuildPhaseKind.Build }, phases);
        var online = Assert.IsType<GraphOnlineRebuildFailure>(
            GraphFailures.Inspect(failure!)
                ?.OnlineRebuild);

        Assert.Equal(GraphRebuildActivationState.Unknown, online.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, online.Recovery);
        Assert.Equal(GraphRecoveryRequirement.Required, before.Recovery);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, after.Recovery);
    }
}
