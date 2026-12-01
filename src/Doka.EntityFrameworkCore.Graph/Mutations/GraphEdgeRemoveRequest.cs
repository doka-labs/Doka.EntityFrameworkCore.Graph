namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains provenance even when native removal ultimately proves the edge already absent.</summary>
internal sealed record GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(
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
}
