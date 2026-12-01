namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphOnlineCleanupRegressionTests
{
    /// <summary>Preserves strict active coverage while retired FK dependants are withdrawn or recovered.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RebuildOnlineAsync_DestructiveWritersAndInterruptedCleanup_PreserveActiveAndRetiredFkBoundaries(
        string target,
        string layout,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, cancellationToken);
        await using var caller = database.CreateContext();
        await caller.Database.OpenConnectionAsync(cancellationToken);
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cleanups = 0;
        var rollbackRows = -1L;
        var source = "unselected-cleanup-control";
        Control? control = null;
        var liveWrite = false;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        cleanups++;
                    }

                    // WHY: RebuildOnlineAsync awaits each phase callback before the captured test resources leave
                    // scope.
                    // ReSharper disable once AccessToDisposedClosure
                    await using (var host = database.CreateContext())
                    await using (var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken))
                    {
                        await phase.ExecuteAsync(Scope(host), callbackCancellationToken);

                        if (scenario is "rollback-cleanup"
                            && cleanups == 2)
                        {
                            await transaction.RollbackAsync(callbackCancellationToken);

                            return;
                        }

                        await transaction.CommitAsync(callbackCancellationToken);
                    }

                    if (phase.Kind is not GraphRebuildPhaseKind.Cleanup
                        || cleanups != 1)
                    {
                        return;
                    }

                    source = await SelectRetiredSourceAsync(

                        // WHY: RebuildOnlineAsync awaits each phase callback before the captured test resources leave
                        // scope.
                        // ReSharper disable once AccessToDisposedClosure
                        caller,
                        scenario is "host-delete-zero-owner",
                        scenario is "graph-detach-remaining",
                        callbackCancellationToken);

                    // WHY: RebuildOnlineAsync awaits each phase callback before the captured test resources leave
                    // scope.
                    // ReSharper disable once AccessToDisposedClosure
                    control = await ReadControlAsync(caller, source, callbackCancellationToken);
                    _output.WriteLine(
                        "ONLINE_CLEANUP_RETIRED_CONTROL "
                        + JsonSerializer.Serialize(
                            new
                            {
                                Target = target,
                                Layout = layout,
                                Scenario = scenario,
                                Source = source,
                                Facts = control,
                            }));

                    if (control.Phase != (byte)GraphOnlineRebuildStage.Cleaning
                        || control.RetiredRows <= 64
                        || control.Owners == 0
                        || (scenario is "host-delete-zero-owner"
                            ? control.Arcs != 0
                            : control.Arcs == 0))
                    {
                        throw new InvalidOperationException(
                            "The native control did not establish its retired FK case.");
                    }

                    // WHY: RebuildOnlineAsync awaits each phase callback before the captured test resources leave
                    // scope.
                    // ReSharper disable once AccessToDisposedClosure
                    await using var writer = database.CreateContext();
                    await using var write = await writer.Database.BeginTransactionAsync(
                        IsolationLevel.RepeatableRead,
                        callbackCancellationToken);

                    if (scenario is "graph-detach-remaining")
                    {
                        await Scope(writer)
                            .Mutations()
                            .Node(source)
                            .DetachAsync(callbackCancellationToken);
                    }
                    else if (scenario is "host-delete-remaining" or "host-delete-zero-owner")
                    {
                        var original = await writer
                            .Set<MaintenanceFixture.Original>()
                            .SingleAsync(
                                row =>
                                    row.GraphId == 7 && row.From == source,
                                callbackCancellationToken);

                        writer.Remove(original);
                        await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, callbackCancellationToken);
                    }
                    else
                    {
                        writer.Add(
                            new MaintenanceFixture.Node
                            {
                                StorageId = new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff"),
                                GraphId = 7,
                                Id = "during-cleanup",
                                Enabled = true,
                                Payload = "ok",
                            });

                        await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, callbackCancellationToken);
                    }

                    liveWrite = await Scope(writer)
                        .CanReachAsync("first", "second", callbackCancellationToken);

                    await write.CommitAsync(callbackCancellationToken);

                    if (scenario is "cancel-cleanup")
                    {
                        // WHY: RebuildOnlineAsync awaits each phase callback before the captured test resources leave
                        // scope.
                        // ReSharper disable once AccessToDisposedClosure
                        await forward.CancelAsync();
                    }
                },
                forward.Token));

        var before = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        if (scenario is "rollback-cleanup")
        {
            rollbackRows = (await ReadControlAsync(caller, source, cancellationToken)).RetiredRows;
        }

        await using var recovery = database.CreateContext();
        var recoveryCalls = 0;
        var recovered = await Scope(recovery)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                async (phase, callbackCancellationToken) =>
                {
                    recoveryCalls++;
                    await using var host = database.CreateContext();
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken);

                    await phase.ExecuteAsync(Scope(host), callbackCancellationToken);
                    await transaction.CommitAsync(callbackCancellationToken);
                },
                cancellationToken);

        var remaining = await ReadControlAsync(caller, source, cancellationToken);
        await using var inspection =
            await caller.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var validation = await Scope(caller)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var reachable = await Scope(caller)
            .CanReachAsync("first", "second", cancellationToken);

        var chain = await Scope(caller)
            .CanReachAsync("chain-001", "chain-073", cancellationToken);

        // Assert
        if (scenario is not ("rollback-cleanup" or "cancel-cleanup"))
        {
            Assert.Null(failure);
        }

        Assert.NotNull(control);
        Assert.True(liveWrite);
        Assert.True(reachable);
        Assert.True(validation.IsValid);
        Assert.Equal(0L, remaining.RetiredRows);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, recovered.Activation);
        Assert.Equal(0, database.Probe.OpenReaders);

        if (scenario is "rollback-cleanup" or "cancel-cleanup")
        {
            Assert.NotNull(failure);
            Assert.Equal(GraphRecoveryRequirement.Required, before.Recovery);
            Assert.Equal(GraphRebuildPhaseKind.Cleanup, before.RequiredPhase);
            Assert.True(recoveryCalls > 1);
            Assert.True(chain);

            if (scenario is "rollback-cleanup")
            {
                Assert.IsType<InvalidOperationException>(failure);
                Assert.Equal(control.RetiredRows, rollbackRows);
            }
            else
            {
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
            }
        }
        else
        {
            Assert.False(chain);
            Assert.True(cleanups > 1);
        }
    }
}
