namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>Starting another rebuild cannot overwrite durable cleanup ownership after activation.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task PendingCleanupMustBeRecoveredBeforeANewRebuildCanStart(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        var cleanup = new InvalidOperationException("Leave committed activation pending explicit cleanup.");
        _ = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        throw cleanup;
                    }

                    await ExecuteAsync(database, phase, cancellation);
                },
                token));

        var phases = new List<GraphRebuildPhaseKind>();

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, cancellation) =>
                {
                    phases.Add(phase.Kind);

                    return ExecuteAsync(database, phase, cancellation);
                },
                token));

        var current = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        var recovered = await Scope(caller)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, cancellation) => ExecuteAsync(database, phase, cancellation),
                token);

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
    public async Task RetainedPhaseCannotStartAfterTheRunnerHasCompleted(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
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
                token));

        await using var lateHost = Context(database);
        await using var transaction = await lateHost.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var lateFailure = await Record.ExceptionAsync(() => retained!.ExecuteAsync(Scope(lateHost), token));
        await transaction.RollbackAsync(token);
        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        // Assert
        Assert.IsType<InvalidOperationException>(outerFailure);
        Assert.IsType<InvalidOperationException>(lateFailure);
        Assert.Contains("completed this phase boundary", lateFailure!.Message, StringComparison.Ordinal);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
    }

    /// <summary>Lost Abort acknowledgement is reconciled from the actual final durable state.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CommittedAbortWithALostAcknowledgementDoesNotReportStaleRecoveryRequired(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        var primary = new InvalidOperationException("The forward Host response was lost.");
        var abortResponse = new InvalidOperationException("Abort committed, but its Host response was lost.");

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    await ExecuteAsync(database, phase, cancellation);

                    if (phase.Kind is GraphRebuildPhaseKind.Abort)
                    {
                        throw abortResponse;
                    }

                    throw primary;
                },
                token));

        var observed = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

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
    public async Task LostAbortResponseAndUnavailableFinalObservationReportUnknown(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, token);
        await using var caller = Context(database);
        var primary = new InvalidOperationException("The forward Host response was lost.");
        var abortResponse = new InvalidOperationException("The committed Abort response was lost.");

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, cancellation) =>
                {
                    await ExecuteAsync(database, phase, cancellation);

                    if (phase.Kind is GraphRebuildPhaseKind.Abort)
                    {
                        await caller.DisposeAsync();
                        throw abortResponse;
                    }

                    throw primary;
                },
                token));

        await using var current = Context(database);
        var actual = await Scope(current)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        // Assert
        Assert.Same(primary, failure);
        var info = Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(failure!));
        Assert.Contains(abortResponse, info.CleanupFailures);
        Assert.Contains(info.CleanupFailures, exception => exception is ObjectDisposedException);
        Assert.Equal(GraphRebuildActivationState.Unknown, info.OnlineRebuild!.Activation);
        Assert.Equal(GraphRecoveryRequirement.Unknown, info.OnlineRebuild.Recovery);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, actual.Recovery);
    }
}
