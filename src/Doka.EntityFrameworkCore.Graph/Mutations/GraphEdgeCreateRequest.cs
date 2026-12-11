namespace Doka.EntityFrameworkCore.Graph;

// WHY: TEdgeKey binds the request to its graph's key types; the executors take it with all three key types.
// ReSharper disable UnusedTypeParameter
internal sealed record GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    EdgeInput<TNodeKey> Structure
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull

// ReSharper restore UnusedTypeParameter
{
    /// <summary>Gets the source node key carrier, created once for every engine call of this input.</summary>
    internal GraphSourceKey<TNodeKey> SourceCarrier => field ??= GraphSourceKey.Of(Structure.Source);

    /// <summary>Gets the target node key carrier, created once for every engine call of this input.</summary>
    internal GraphSourceKey<TNodeKey> TargetCarrier => field ??= GraphSourceKey.Of(Structure.Target);
}
