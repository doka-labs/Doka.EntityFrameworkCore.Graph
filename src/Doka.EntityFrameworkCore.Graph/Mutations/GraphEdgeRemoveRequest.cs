namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains provenance even when native removal ultimately proves the edge already absent.</summary>
internal record GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    TEdgeKey Key,
    GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ReferenceOperand
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets the edge key carrier, created once for every engine call of this request.</summary>
    internal GraphSourceKey<TEdgeKey> KeyCarrier => field ??= GraphSourceKey.Of(Key);

    // WHY: Plain removal, exchange, cost and temporal operations share the same request shape.
    // Only the explicit Host path needs storage for a callback.
    internal Func<CancellationToken, Task>? HostChange => (this as WithHost)?.Callback;

    internal sealed record WithHost(
        GraphMutationBinding<TGraphKey> Binding,
        TEdgeKey Key,
        GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ReferenceOperand,
        Func<CancellationToken, Task> Callback
    ) : GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, Key, ReferenceOperand);
}
