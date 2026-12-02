namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves explicit structure and the original complete-reference operand until every terminal.</summary>
internal sealed record GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    TEdgeKey Key,
    EdgeInput<TNodeKey> Structure,
    GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ReferenceOperand
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets the edge key carrier, created once for every engine call of this request.</summary>
    internal GraphSourceKey<TEdgeKey> KeyCarrier => field ??= GraphSourceKey.Of(Key);

    /// <summary>Gets the source node key carrier, created once for every engine call of this request.</summary>
    internal GraphSourceKey<TNodeKey> SourceCarrier => field ??= GraphSourceKey.Of(Structure.Source);

    /// <summary>Gets the target node key carrier, created once for every engine call of this request.</summary>
    internal GraphSourceKey<TNodeKey> TargetCarrier => field ??= GraphSourceKey.Of(Structure.Target);
}
