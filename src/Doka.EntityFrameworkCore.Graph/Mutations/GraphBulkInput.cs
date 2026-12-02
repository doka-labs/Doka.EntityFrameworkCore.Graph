namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphBulkInput<TNodeKey, TEdgeKey, TData, TCorrelation>(
    GraphValue<TEdgeKey> Key,
    EdgeInput<TNodeKey> Structure,
    GraphValue<TData> Data,

    // WHY: GraphMutationInputLayout reads this member inside the normalizer expression tree.
    // ReSharper disable once NotAccessedPositionalProperty.Global
    TCorrelation Correlation
)
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull
{
    /// <summary>Gets the source node key carrier, created once for every engine call of this input.</summary>
    internal GraphSourceKey<TNodeKey> SourceCarrier => field ??= GraphSourceKey.Of(Structure.Source);

    /// <summary>Gets the target node key carrier, created once for every engine call of this input.</summary>
    internal GraphSourceKey<TNodeKey> TargetCarrier => field ??= GraphSourceKey.Of(Structure.Target);
}
