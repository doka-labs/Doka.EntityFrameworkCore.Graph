namespace Doka.EntityFrameworkCore.Graph;

// WHY: TEdgeKey binds the request to its graph's key types; the executors take it with all three key types.
// ReSharper disable UnusedTypeParameter
internal sealed record GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    TNodeKey Key,
    GraphNodeMutationOperation Operation,
    Func<CancellationToken, Task>? HostChange
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull

// ReSharper restore UnusedTypeParameter
{
    /// <summary>Gets the node key carrier, created once for every engine call of this request.</summary>
    internal GraphSourceKey<TNodeKey> KeyCarrier => field ??= GraphSourceKey.Of(Key);
}
