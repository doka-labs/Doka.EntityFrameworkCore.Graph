namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphOnlineRebuildTests
{
    /// <summary>Preserves the activated owner's cleanup obligation before another preparation can begin.</summary>
    [Theory]
    [MemberData(nameof(LifecycleCases))]
    public async Task PendingCleanupAsync_PendingCleanup_PreservesItsOwnerUntilExplicitRecoveryBeforeTheNextRebuild(
        string target,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, false, cancellationToken);
        var interrupted = new InvalidOperationException("Leave the first committed activation pending cleanup.");

        // Act
        var result = named
            ? await PendingCleanupAsync(database, NamedScope, interrupted, cancellationToken)
            : await PendingCleanupAsync(database, SimpleScope, interrupted, cancellationToken);

        // Assert
        Assert.Same(interrupted, result.FirstFailure);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(result.SecondFailure)
                .Reason);

        Assert.Equal([GraphRebuildPhaseKind.PrepareCapture], result.SecondPhases);
        Assert.Equal(result.FirstHeader, result.PreservedHeader);
        Assert.Equal(result.FirstToken, result.PreservedToken);
        Assert.True(result.FirstHeader.HasToken);
        Assert.NotNull(result.FirstHeader.Revision);
        Assert.Equal((byte)GraphOnlineRebuildStage.Activated, result.PreservedHeader.Phase);
        Assert.Null(result.PreservedHeader.Target);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, result.BeforeRecovery.Activation);
        Assert.Equal(GraphRecoveryRequirement.Required, result.BeforeRecovery.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.Cleanup, result.BeforeRecovery.RequiredPhase);
        Assert.True(result.ActiveRead);
        Assert.True(result.Valid);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, result.AfterRecovery.Recovery);
        Assert.Equal(GraphRebuildActivationState.ReplacementActive, result.AfterRecovery.Activation);
        Assert.Equal(GraphRebuildMode.Online, result.NextMode);
        Assert.True(result.NextHeader.Active > result.PreservedHeader.Active);
        Assert.Equal((byte)GraphOnlineRebuildStage.Cleaned, result.NextHeader.Phase);
        Assert.Null(result.NextHeader.Target);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task<PendingCleanupResult> PendingCleanupAsync<TEdgeKey>(
        NativeDatabase database,
        Func<NativeContext, long, GraphScope<long, string, TEdgeKey>> scope,
        Exception interruption,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        await using var caller = database.CreateContext();
        await caller.Database.OpenConnectionAsync(cancellationToken);
        var firstFailure = await Record.ExceptionAsync(() => scope(caller, 7L)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    if (phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        throw interruption;
                    }

                    await ExecuteAsync(database, scope, phase, callbackCancellationToken);
                },
                cancellationToken));

        var firstHeader = await ReadOnlineHeaderAsync(caller, cancellationToken);
        var firstToken = await ReadOnlineOwnerTokenAsync(caller, cancellationToken);
        var phases = new List<GraphRebuildPhaseKind>();
        var secondFailure = await Record.ExceptionAsync(() => scope(caller, 7L)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, callbackCancellationToken) =>
                {
                    phases.Add(phase.Kind);

                    return ExecuteAsync(database, scope, phase, callbackCancellationToken);
                },
                cancellationToken));

        var preservedHeader = await ReadOnlineHeaderAsync(caller, cancellationToken);
        var preservedToken = await ReadOnlineOwnerTokenAsync(caller, cancellationToken);
        var before = await scope(caller, 7L)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        var activeRead = await ReadPairAsync(database, scope, "first", "second", cancellationToken);
        var valid = await ValidateLifecycleAsync(database, scope, cancellationToken);
        var recovered = await scope(caller, 7L)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, callbackCancellationToken) => ExecuteAsync(database, scope, phase, callbackCancellationToken),
                cancellationToken);

        var next = await scope(caller, 7L)
            .Maintenance()
            .RebuildOnlineAsync(
                (phase, callbackCancellationToken) => ExecuteAsync(database, scope, phase, callbackCancellationToken),
                cancellationToken);

        var nextHeader = await ReadOnlineHeaderAsync(caller, cancellationToken);

        return new PendingCleanupResult(
            firstFailure,
            secondFailure,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            phases.ToArray(),
            firstHeader,
            preservedHeader,
            firstToken,
            preservedToken,
            before,
            recovered,
            activeRead,
            valid,
            next.Mode,
            nextHeader);
    }

    private static async Task<byte[]> ReadOnlineOwnerTokenAsync(
        NativeContext caller,
        CancellationToken cancellationToken
    )
    {
        await using var command = caller
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SELECT `OnlineToken` FROM `Maint_Scope` WHERE `S0` = 7";
        var result = await command.ExecuteScalarAsync(cancellationToken);

        return result is byte[] { Length: 32 } ownership
            ? ownership
            : throw new InvalidOperationException("The activated pending operation must retain its complete owner.");
    }

    private sealed record PendingCleanupResult(
        Exception? FirstFailure,
        Exception? SecondFailure,
        GraphRebuildPhaseKind[] SecondPhases,
        OnlineHeader FirstHeader,
        OnlineHeader PreservedHeader,
        byte[] FirstToken,
        byte[] PreservedToken,
        GraphOnlineRebuildStatus BeforeRecovery,
        GraphOnlineRebuildStatus AfterRecovery,
        bool ActiveRead,
        bool Valid,
        GraphRebuildMode NextMode,
        OnlineHeader NextHeader
    );
}
