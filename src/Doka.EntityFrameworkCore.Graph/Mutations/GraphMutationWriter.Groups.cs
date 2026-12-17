namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Executes awaited mutations under one rollback boundary and execution budget.</summary>
    /// <param name="work">The serialized child operations; the Host owns saving and committing.</param>
    /// <param name="cancellationToken">Cancels forward work.</param>
    /// <returns>The completed group receipt.</returns>
    public Task<GraphGroupReceipt> ExecuteAsync(
        [InstantHandle(RequireAwait = true)]
        Func<GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task> work,
        CancellationToken cancellationToken
    ) => GraphOperationDiagnostics.RunAsync(
        GraphTelemetryOperation.Group,
        Binding.Descriptor.ProviderName,
        (Writer: this, Work: work),
        static (state, operationCancellationToken) => state
            .Writer
            .Binding
            .ResolveExecutor()
            .ExecuteGroupAsync(
                state.Writer,
                state.Work,
                null,
                null,
                false,
                false,
                operationCancellationToken),
        null,
        cancellationToken);

    /// <summary>Describes the exact structural reachability relation around an atomic group.</summary>
    /// <returns>An immutable request bound to this complete graph.</returns>
    public GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> ReachabilityDelta() => new(Binding);

    /// <summary>Requests exact initial-to-final reachability changes.</summary>
    /// <param name="request">The bound relation selection.</param>
    /// <returns>An immutable capture description.</returns>
    public GraphMutationCapture<TGraphKey, TNodeKey, TEdgeKey> WithReachabilityDelta(
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> request
    ) => new(this, request, false);

    /// <summary>Requests direct edge changes independently of transitive reachability.</summary>
    /// <returns>An immutable capture description.</returns>
    public GraphMutationCapture<TGraphKey, TNodeKey, TEdgeKey> WithDirectChanges() => new(this, null, true);
}
