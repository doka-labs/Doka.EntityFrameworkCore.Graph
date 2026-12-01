namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>New maintenance objects adopt durable capture ownership after the old runner is lost.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task Context_Interrupted_CaptureIsRecoveredFromTheDatabaseByNewContextsAndPhaseObjects(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var interrupted = new InvalidOperationException("The original Host runner is unavailable.");
        var unavailableRecovery = new InvalidOperationException("The original Host recovery runner is unavailable.");
        Exception? failure;

        // Act
        await using (var caller = Context(database))
        {
            failure = await Record.ExceptionAsync(() => Scope(caller)
                .Maintenance()
                .RebuildOnlineAsync(
                    async (phase, callbackCancellationToken) =>
                    {
                        if (phase.Kind is GraphRebuildPhaseKind.Abort)
                        {
                            throw unavailableRecovery;
                        }

                        // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer
                        // resource is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        await ExecuteAsync(database, phase, callbackCancellationToken);
                        throw interrupted;
                    },
                    cancellationToken));
        }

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
        Assert.Same(interrupted, failure);
        var info = Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(failure!));
        Assert.Contains(unavailableRecovery, info.CleanupFailures);
        Assert.Equal(GraphRecoveryRequirement.Required, info.OnlineRebuild!.Recovery);
        Assert.Equal(GraphRebuildPhaseKind.Abort, observed.RequiredPhase);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, recovered.Recovery);
        Assert.Equal(GraphRebuildActivationState.NoReplacementActive, recovered.Activation);
    }
}
