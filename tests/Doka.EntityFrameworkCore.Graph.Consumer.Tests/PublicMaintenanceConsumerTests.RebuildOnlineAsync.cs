namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMaintenanceConsumerTests
{
    /// <summary>Runs online phases only in explicit Host transactions and preserves the exact relation.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task RebuildOnlineAsync_Online_RebuildUsesCommittedHostPhasesAndKeepsExactReachability(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await InitializeAsync(database, cancellationToken);
        await using var caller = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        List<GraphRebuildPhaseKind> phases = [];
        List<bool> retainedTransactions = [];
        var before = await ReadReachabilityAsync(database, cancellationToken);

        // Act
        var receipt = await Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, callbackCancellationToken) =>
                    RunHostPhaseAsync(database, phase, phases, retainedTransactions, callbackCancellationToken),
                cancellationToken);

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var after = await ReadReachabilityAsync(database, cancellationToken);
        await using var inspection =
            database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));

        await using var read =
            await inspection.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var validation = await Scope(inspection)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildMode.Online, receipt.Mode);
        Assert.NotEmpty(receipt.Targets);
        Assert.Equal(GraphRebuildPhaseKind.PrepareCapture, phases[0]);
        Assert.Contains(GraphRebuildPhaseKind.Build, phases);
        Assert.Contains(GraphRebuildPhaseKind.Activate, phases);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, phases[^1]);
        Assert.DoesNotContain(GraphRebuildPhaseKind.Abort, phases);
        Assert.Equal(phases.Count, retainedTransactions.Count);
        Assert.All(retainedTransactions, Assert.True);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, status.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
        Assert.Null(status.RequiredPhase);
        Assert.Equal(new long[] { 2, 3 }, before);
        Assert.Equal(before, after);
        Assert.True(validation.IsValid);
        Assert.Null(caller.Database.CurrentTransaction);
        Assert.Empty(caller.ChangeTracker.Entries());
    }

    /// <summary>Inspects committed activation after cleanup failure and recovers from a fresh public binding.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task RebuildOnlineAsync_CleanupFailure_ExposesRecoveryAndAFreshHostFinishesWithoutReactivation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await InitializeAsync(database, cancellationToken);
        await using var caller = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        var expected = new InvalidOperationException("The consumer cannot run its cleanup callback.");
        List<GraphRebuildPhaseKind> committed = [];
        List<bool> retainedTransactions = [];
        List<GraphRebuildPhaseKind> recoveryPhases = [];
        var before = await ReadReachabilityAsync(database, cancellationToken);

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

                    // WHY: The awaited rebuild completes its phase callbacks and failure cleanup before the database is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await RunHostPhaseAsync(
                        database,
                        phase,
                        committed,
                        retainedTransactions,
                        callbackCancellationToken);
                },
                cancellationToken));

        var boundary = failure is null
            ? null
            : GraphFailures.Inspect(failure)
                ?.OnlineRebuild;

        await using var recovery =
            database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));

        var pending = await Scope(recovery)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var activeRelation = await ReadReachabilityAsync(database, cancellationToken);
        var recovered = await Scope(recovery)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, callbackCancellationToken) =>
                    RunHostPhaseAsync(database, phase, recoveryPhases, retainedTransactions, callbackCancellationToken),
                cancellationToken);

        var after = await ReadReachabilityAsync(database, cancellationToken);
        await using var inspection =
            database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));

        await using var read =
            await inspection.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var validation = await Scope(inspection)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.NotNull(boundary);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, boundary.FailedPhase);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, boundary.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, boundary.Recovery);
        Assert.Contains(GraphRebuildPhaseKind.Activate, committed);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, pending.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, pending.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, pending.RequiredPhase);
        Assert.NotEmpty(recoveryPhases);
        Assert.All(recoveryPhases, phase => Assert.Equal(GraphRebuildPhaseKind.Cleanup, phase));
        Assert.All(retainedTransactions, Assert.True);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, recovered.Activation);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
        Assert.Null(recovered.RequiredPhase);
        Assert.Equal(new long[] { 2, 3 }, before);
        Assert.Equal(before, activeRelation);
        Assert.Equal(before, after);
        Assert.True(validation.IsValid);
        Assert.Null(caller.Database.CurrentTransaction);
        Assert.Null(recovery.Database.CurrentTransaction);
    }
}
