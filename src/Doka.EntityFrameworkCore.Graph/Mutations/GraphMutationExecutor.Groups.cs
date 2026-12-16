namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphMutationExecutor
{
    internal virtual Task<GraphGroupReceipt> ExecuteGroupAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> writer,
        Func<GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task> work,
        Func<GraphMutationEffects<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, Task>? consume,
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>? delta,
        bool direct,
        bool saved,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "The registered native executor does not implement atomic mutation groups.");

    internal virtual GraphSupport InspectGroup<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey>? delta,
        bool direct
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => GraphQueryQualification.Combine(
        Qualify<TGraphKey, TNodeKey, TEdgeKey>(binding, GraphEdgeMutationOperation.Ensure),
        new GraphSupport(
            GraphSupportStatus.Unsupported,
            [new GraphSupportRequirement("AtomicMutationGroupExecutorRequired")]));
}
