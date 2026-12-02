namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>Capture stays live across bounded batches, actual Graph writes and an actual Host save.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_CommittedOnline_RebuildCapturesInterveningGraphAndHostWrites(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        List<GraphRebuildPhaseKind> phases = [];
        var savedHost = false;

        // Act
        var receipt = await Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    phases.Add(phase.Kind);
                    await ExecuteAsync(database, phase, callbackCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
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

                        await transaction.CommitAsync(callbackCancellationToken);
                    }

                    if (phase.Kind is GraphRebuildPhaseKind.Build
                        && !savedHost)
                    {
                        savedHost = true;
                        await using var writer = Context(database);
                        await using var transaction = await writer.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            callbackCancellationToken);

                        var original = await writer.Edges.SingleAsync(row => row.Id == 30, callbackCancellationToken);
                        original.Target = 75;
                        await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, callbackCancellationToken);
                        await transaction.CommitAsync(callbackCancellationToken);
                    }
                },
                cancellationToken);

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        await using var inspection = await caller.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var report = await Scope(caller)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var reachable = await Scope(caller)
            .CanReachAsync(1, 80, cancellationToken);

        var removed = await caller
            .Edges
            .AsNoTracking()
            .AnyAsync(row => row.Id == 20, cancellationToken);

        var changed = await caller
            .Edges
            .AsNoTracking()
            .SingleAsync(row => row.Id == 30, cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildMode.Online, receipt.Mode);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, status.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.PrepareCapture, phases[0]);
        Assert.True(phases.Count(kind => kind is GraphRebuildPhaseKind.Build) >= 2);
        Assert.Equal(GraphRebuildPhaseKind.Activate, phases[phases.IndexOf(GraphRebuildPhaseKind.Cleanup) - 1]);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, phases[^1]);
        Assert.True(report.IsValid);
        Assert.True(reachable);
        Assert.False(removed);
        Assert.Equal(75L, changed.Target);
    }

    /// <summary>Returning after rollback cannot authorize a dependent build or activation phase.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_Callback_ReturnAfterRollbackIsNotCommitProof(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        List<GraphRebuildPhaseKind> phases = [];

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    phases.Add(phase.Kind);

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
        Assert.Equal([GraphRebuildPhaseKind.PrepareCapture], phases);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
        Assert.NotNull(
            GraphFailures.Inspect(failure)
                ?.OnlineRebuild);
    }

    /// <summary>A swallowed wrong-binding Execute failure still prevents all dependent phases.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_WrongBindingFailure_RemainsVisibleWhenTheHostCallbackCatchesIt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        Exception? caught = null;
        var callbacks = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    callbacks++;

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await using var host = Context(database);
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken);

                    caught = await Record.ExceptionAsync(() => phase.ExecuteAsync(
                        host
                            .Graph<OtherOnlineGraph>()
                            .InGraph(1L),
                        callbackCancellationToken));

                    await transaction.RollbackAsync(callbackCancellationToken);
                },
                cancellationToken));

        // Assert
        Assert.NotNull(caught);
        Assert.Same(caught, failure);
        Assert.Equal(1, callbacks);
        Assert.Equal(
            GraphRebuildPhaseKind.PrepareCapture,
            GraphFailures.Inspect(failure!)
                ?.OnlineRebuild?.FailedPhase);
    }

    /// <summary>Cancellation after committed capture still runs Abort using an independent recovery token.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_Canceled_ForwardWorkDoesNotCancelRequiredCaptureRecovery(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var aborted = false;
        var abortWasCanceled = false;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, phaseCancellationToken) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Abort)
                    {
                        aborted = true;
                        abortWasCanceled = phaseCancellationToken.IsCancellationRequested;
                    }

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await ExecuteAsync(database, phase, phaseCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                        // resource is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        await cancellation.CancelAsync();
                    }
                },
                cancellation.Token));

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.True(aborted);
        Assert.False(abortWasCanceled);
        Assert.Equal(GraphRebuildActivationState.NoReplacementActive, status.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
    }

    /// <summary>Cleanup failure preserves committed replacement and supports explicit independent recovery.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_CleanupFailure_ReportsActiveReplacementAndExplicitCleanupFinishesIt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        var expected = new InvalidOperationException("Host cleanup was deliberately not dispatched.");

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        throw expected;
                    }

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await ExecuteAsync(database, phase, callbackCancellationToken);
                },
                cancellationToken));

        await using var recoveredHost = Context(database);
        var statusBefore = await Scope(recoveredHost)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var statusAfter = await Scope(recoveredHost)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, callbackCancellationToken) => ExecuteAsync(database, phase, callbackCancellationToken),
                cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        var online = Assert.IsType<GraphOnlineRebuildFailure>(
            GraphFailures.Inspect(failure!)
                ?.OnlineRebuild);

        Assert.Equal(GraphRebuildActivationState.ReplacementActive, online.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, online.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, statusBefore.RequiredPhase);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, statusAfter.Recovery);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, statusAfter.Activation);
    }

    /// <summary>Loss of the observing rental cannot turn a possibly committed activation into false.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_UnavailableActivationObservation_RemainsUnknownAndDoesNotDeleteTheReplacement(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        List<GraphRebuildPhaseKind> phases = [];

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    phases.Add(phase.Kind);

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await ExecuteAsync(database, phase, callbackCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.Activate)
                    {
                        // WHY: This awaited phase deliberately disposes the still-live caller; the callback does not
                        // use it afterward.
                        // ReSharper disable once AccessToDisposedClosure
                        // ReSharper disable once DisposeOnUsingVariable
                        await caller.DisposeAsync();
                    }
                },
                cancellationToken));

        await using var current = Context(database);
        var observed = await Scope(current)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var recovered = await Scope(current)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, callbackCancellationToken) => ExecuteAsync(database, phase, callbackCancellationToken),
                cancellationToken);

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        var online = Assert.IsType<GraphOnlineRebuildFailure>(
            GraphFailures.Inspect(failure)
                ?.OnlineRebuild);

        Assert.Equal(GraphRebuildActivationState.Unknown, online.Activation);
        Assert.Equal(GraphRecoveryRequirement.Unknown, online.Recovery);
        Assert.DoesNotContain(GraphRebuildPhaseKind.Abort, phases);
        Assert.DoesNotContain(GraphRebuildPhaseKind.Cleanup, phases);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, observed.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, observed.Recovery);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
    }
}
