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
{
    /// <summary>Gets the source node key carrier, created once for every engine call of this input.</summary>
    internal GraphSourceKey<TNodeKey> SourceCarrier => field ??= GraphSourceKey.Of(Structure.Source);

    /// <summary>Gets the target node key carrier, created once for every engine call of this input.</summary>
    internal GraphSourceKey<TNodeKey> TargetCarrier => field ??= GraphSourceKey.Of(Structure.Target);
}

// ReSharper restore UnusedTypeParameter

public sealed partial class GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Creates an independent edge using the actual mapped native key producer.</summary>
    /// <param name="structure">The explicit original-edge structure.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The exact inserted edge reference, independent of endpoint equality.</returns>
    public Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> CreateEdgeAsync(
        EdgeInput<TNodeKey> structure,
        CancellationToken cancellationToken
    )
    {
        RequireNamed();

        return Binding
            .ResolveExecutor()
            .ExecuteCreateAsync(
                new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, structure),
                cancellationToken);
    }
}

public sealed partial class GraphEdgeDataWriter<TGraphKey, TNodeKey, TEdgeKey, TData>
{
    /// <summary>Creates an independent edge with supplied typed creation data.</summary>
    /// <param name="structure">The explicit original-edge structure.</param>
    /// <param name="values">The explicitly supplied mapped data.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The exact inserted edge reference from native output.</returns>
    public Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> CreateEdgeAsync(
        EdgeInput<TNodeKey> structure,
        TData values,
        CancellationToken cancellationToken
    )
    {
        _writer.RequireNamed();

        return Binding
            .ResolveExecutor()
            .ExecuteCreateAsync(
                new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, structure),
                Mapping,
                values,
                cancellationToken);
    }
}
