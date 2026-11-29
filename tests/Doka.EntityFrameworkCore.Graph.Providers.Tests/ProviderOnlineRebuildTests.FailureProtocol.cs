namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>Starting another rebuild cannot overwrite durable cleanup ownership after activation.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_PendingCleanup_MustBeRecoveredBeforeANewRebuildCanStart(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        var cleanup = new InvalidOperationException("Leave committed activation pending explicit cleanup.");
        _ = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        throw cleanup;
                    }

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await ExecuteAsync(database, phase, callbackCancellationToken);
                },
                cancellationToken));

        var phases = new List<GraphRebuildPhaseKind>();

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, callbackCancellationToken) =>
                {
                    phases.Add(phase.Kind);

                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    return ExecuteAsync(database, phase, callbackCancellationToken);
                },
                cancellationToken));

        var current = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var recovered = await Scope(caller)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, callbackCancellationToken) => ExecuteAsync(database, phase, callbackCancellationToken),
                cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal([GraphRebuildPhaseKind.PrepareCapture], phases);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, current.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, current.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, current.RequiredPhase);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
    }

    /// <summary>A retained phase cannot execute after its runner and failed invocation completed.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_RetainedPhase_CannotStartAfterTheRunnerHasCompleted(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        GraphRebuildPhase<long, long, long>? retained = null;

        // Act
        var outerFailure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, _) =>
                {
                    retained = phase;

                    return Task.CompletedTask;
                },
                cancellationToken));

        await using var lateHost = Context(database);
        await using var transaction = await lateHost.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var lateFailure = await Record.ExceptionAsync(() => retained!.ExecuteAsync(Scope(lateHost), cancellationToken));
        await transaction.RollbackAsync(cancellationToken);
        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(outerFailure);
        Assert.IsType<InvalidOperationException>(lateFailure);
        Assert.Contains("completed this phase boundary", lateFailure.Message, StringComparison.Ordinal);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
    }

    /// <summary>Lost Abort acknowledgement is reconciled from the actual final durable state.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_CommittedAbortWithALostAcknowledgement_DoesNotReportStaleRecoveryRequired(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        var primary = new InvalidOperationException("The forward Host response was lost.");
        var abortResponse = new InvalidOperationException("Abort committed, but its Host response was lost.");

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await ExecuteAsync(database, phase, callbackCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.Abort)
                    {
                        throw abortResponse;
                    }

                    throw primary;
                },
                cancellationToken));

        var observed = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        // Assert
        Assert.Same(primary, failure);
        var info = Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(failure!));
        Assert.Contains(abortResponse, info.CleanupFailures);
        Assert.Equal(GraphRebuildActivationState.NoReplacementActive, info.OnlineRebuild!.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, info.OnlineRebuild.Recovery);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, observed.Recovery);
    }

    /// <summary>An unavailable post-Abort observation invalidates the earlier pre-Abort recovery facts.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_LostAbortResponseAndUnavailableFinalObservation_ReportUnknown(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        var primary = new InvalidOperationException("The forward Host response was lost.");
        var abortResponse = new InvalidOperationException("The committed Abort response was lost.");

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await ExecuteAsync(database, phase, callbackCancellationToken);

                    if (phase.Kind is GraphRebuildPhaseKind.Abort)
                    {
                        // WHY: This awaited phase deliberately disposes the still-live caller; the callback does not
                        // use it afterward.
                        // ReSharper disable once AccessToDisposedClosure
                        // ReSharper disable once DisposeOnUsingVariable
                        await caller.DisposeAsync();
                        throw abortResponse;
                    }

                    throw primary;
                },
                cancellationToken));

        await using var current = Context(database);
        var actual = await Scope(current)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        // Assert
        Assert.Same(primary, failure);
        var info = Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(failure!));
        Assert.Contains(abortResponse, info.CleanupFailures);
        Assert.Contains(
            info.CleanupFailures,
            exception => exception is GraphException { Code: GraphErrorCode.LifetimeExpired });

        Assert.Equal(GraphRebuildActivationState.Unknown, info.OnlineRebuild!.Activation);
        Assert.Equal(GraphRecoveryRequirement.Unknown, info.OnlineRebuild.Recovery);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, actual.Recovery);
    }
}
