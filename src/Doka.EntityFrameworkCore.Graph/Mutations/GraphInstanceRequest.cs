namespace Doka.EntityFrameworkCore.Graph;

// WHY: TNodeKey and TEdgeKey bind the request to its graph's key types; the executors take it with all three
// key types.
// ReSharper disable UnusedTypeParameter
internal sealed record GraphInstanceRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    GraphInstanceMutationOperation Operation,
    Func<CancellationToken, Task>? HostChange
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;

// ReSharper restore UnusedTypeParameter
