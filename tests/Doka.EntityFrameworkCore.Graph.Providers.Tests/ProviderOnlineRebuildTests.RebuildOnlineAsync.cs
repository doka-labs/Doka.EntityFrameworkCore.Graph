namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>Retired compact witnesses cannot restrict active original or node retirement between batches.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_CompactCleanup_WithdrawsOnlyAffectedRetiredDependenciesBeforeActiveNodeDetach(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, compact: true);
        await using var caller = CleanupContext(database, true);
        RequireCompactCleanupTables(caller);
        var changed = false;
        var detached = GraphRemoveOutcome.AlreadyAbsent;
        var validDuringCleanup = false;
        var incompleteRetired = false;

        // Act
        await Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    await using (var host = CleanupContext(database, true))
                    await using (var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken))
                    {
                        await phase.ExecuteAsync(Scope(host), callbackCancellationToken);
                        await transaction.CommitAsync(callbackCancellationToken);
                    }

                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup
                        && !changed)
                    {
                        changed = true;
                        await using var writer = CleanupContext(database, true);
                        await writer.Database.OpenConnectionAsync(callbackCancellationToken);
                        var node = await RetiredCompactEndpointAsync(writer, callbackCancellationToken);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            callbackCancellationToken);

                        detached = (await Scope(writer)
                            .Mutations()
                            .Node(node)
                            .DetachAsync(callbackCancellationToken)).Outcome;

                        validDuringCleanup = (await Scope(writer)
                            .Maintenance()
                            .ValidateAsync(callbackCancellationToken)).IsValid;

                        await transaction.CommitAsync(callbackCancellationToken);
                        incompleteRetired =
                            (await CleanupStateAsync(database, callbackCancellationToken, compact: true)).RetiredRows
                            > 0;
                    }
                },
                cancellationToken);

        var final = await CleanupStateAsync(database, cancellationToken, compact: true);

        // Assert
        Assert.True(changed);
        Assert.Equal(GraphRemoveOutcome.Removed, detached);
        Assert.True(validDuringCleanup);
        Assert.True(incompleteRetired);
        Assert.Equal((byte)4, final.Phase);
        Assert.Equal(0L, final.RetiredRows);
    }

    /// <summary>Bounds physical retirement while active Graph and Host writers continue between commits.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_CleanupBatchesBoundPhysicalDeletesAnd_KeepActiveWritersComplete(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        List<(CleanupState Before, CleanupState After)> batches = [];
        var validDuringCleanup = false;
        var readDuringCleanup = false;
        var hostSaved = 0;

        // Act
        await Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    if (phase.Kind is not GraphRebuildPhaseKind.Cleanup)
                    {
                        await ExecuteAsync(database, phase, callbackCancellationToken);

                        return;
                    }

                    var before = await CleanupStateAsync(database, callbackCancellationToken);
                    await ExecuteAsync(database, phase, callbackCancellationToken);
                    var after = await CleanupStateAsync(database, callbackCancellationToken);
                    batches.Add((before, after));

                    if (batches.Count == 1)
                    {
                        await using var writer = Context(database);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            callbackCancellationToken);

                        await Scope(writer)
                            .Mutations()
                            .Edge(20L)
                            .RemoveAsync(callbackCancellationToken);

                        await Scope(writer)
                            .Mutations()
                            .AddNamedEdgeAsync(500L, new EdgeInput<long>(1, 80), callbackCancellationToken);

                        var changed = await writer.Edges.SingleAsync(row => row.Id == 30, callbackCancellationToken);
                        changed.Target = 75;
                        hostSaved = await writer.SaveGraphHostChangesAsync(
                            writer.SaveChangesAsync,
                            callbackCancellationToken);

                        validDuringCleanup = (await Scope(writer)
                            .Maintenance()
                            .ValidateAsync(callbackCancellationToken)).IsValid;

                        readDuringCleanup = await Scope(writer)
                            .CanReachAsync(1, 80, callbackCancellationToken);

                        await transaction.CommitAsync(callbackCancellationToken);
                    }
                },
                cancellationToken);

        var final = await CleanupStateAsync(database, cancellationToken);

        // Assert
        Assert.True(batches.Count >= 3);
        Assert.All(
            batches,
            batch =>
            {
                Assert.InRange(batch.Before.RetiredRows - batch.After.RetiredRows, 0, 64);
                Assert.Equal(batch.Before.Revision + 1, batch.After.Revision);
                Assert.Equal(batch.Before.Active, batch.After.Active);
            });

        Assert.All(batches.Take(batches.Count - 1), batch => Assert.Equal((byte)6, batch.After.Phase));
        Assert.Equal((byte)4, final.Phase);
        Assert.Equal(0L, final.RetiredRows);
        Assert.True(validDuringCleanup);
        Assert.True(readDuringCleanup);
        Assert.Equal(1, hostSaved);
    }

    /// <summary>Committed partial progress survives cancellation, lost replies and a rolled-back next batch.</summary>
    [Theory]
    [MemberData(nameof(CleanupInterruptions))]
    public async Task RebuildOnlineAsync_InterruptedCleanupResumesFromCommittedRowsAnd_RequiresEachBatchCommit(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        var lost = new InvalidOperationException("A committed cleanup response was lost.");
        var cleanupCount = 0;
        CleanupState? committed = null;
        var recoveryCount = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup
                        && ++cleanupCount == 2
                        && scenario == "rollback")
                    {
                        // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                        // resource is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        await using var host = Context(database);
                        await using var transaction = await host.Database.BeginTransactionAsync(
                            phase.RequiredIsolation,
                            callbackCancellationToken);

                        await phase.ExecuteAsync(Scope(host), callbackCancellationToken);
                        await transaction.RollbackAsync(callbackCancellationToken);

                        return;
                    }

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await ExecuteAsync(database, phase, callbackCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                        // resource is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        committed = await CleanupStateAsync(database, callbackCancellationToken);

                        if (scenario == "cancel")
                        {
                            // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                            // resource is disposed.
                            // WHY: Inject cancellation inline at this controlled callback phase before the boundary
                            // or pending read resumes.
                            // ReSharper disable once AccessToDisposedClosure
                            // ReSharper disable once MethodHasAsyncOverload
                            forward.Cancel();
                        }

                        if (scenario == "lost-response")
                        {
                            throw lost;
                        }
                    }
                },
                forward.Token));

        var interrupted = await CleanupStateAsync(database, cancellationToken);
        var pending = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var recovered = await Scope(caller)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                async (phase, callbackCancellationToken) =>
                {
                    recoveryCount++;
                    await ExecuteAsync(database, phase, callbackCancellationToken);
                },
                cancellationToken);

        var final = await CleanupStateAsync(database, cancellationToken);
        await using var read =
            await caller.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken);

        var valid = (await Scope(caller)
            .Maintenance()
            .ValidateAsync(cancellationToken)).IsValid;

        // Assert
        Assert.NotNull(failure);

        if (scenario == "lost-response")
        {
            Assert.Same(lost, failure);
        }
        else if (scenario == "cancel")
        {
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(failure);
            Assert.Equal(2, cleanupCount);
        }

        Assert.NotNull(committed);
        Assert.Equal(committed, interrupted);
        Assert.Equal((byte)6, interrupted.Phase);
        Assert.True(interrupted.RetiredRows > 0);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, pending.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, pending.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, pending.RequiredPhase);
        Assert.True(recoveryCount >= 2);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
        Assert.Equal((byte)4, final.Phase);
        Assert.Equal(0L, final.RetiredRows);
        Assert.True(valid);
    }
}
