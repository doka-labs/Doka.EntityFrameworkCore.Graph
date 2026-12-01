namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphEdgeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData>
{
    internal GraphMutationBinding<TGraphKey> EdgeBinding => _edge.Binding;

    /// <summary>Atomically replaces the addressed relationship with a named edge and typed creation data.</summary>
    /// <param name="newKey">The explicit replacement key.</param>
    /// <param name="replacement">The explicit replacement structure.</param>
    /// <param name="values">The supplied replacement creation data.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The actual predecessor and resulting replacement reference.</returns>
    public Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>> ReplaceWithNamedAsync(
        TEdgeKey newKey,
        EdgeInput<TNodeKey> replacement,
        TData values,
        CancellationToken cancellationToken
    )
    {
        new GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>(_edge.Binding).RequireNamed();

        return ExchangeAsync(GraphValue.Specified(newKey), replacement, values, cancellationToken);
    }

    /// <summary>Atomically replaces the addressed relationship with a generated edge and typed creation data.</summary>
    /// <param name="replacement">The explicit replacement structure.</param>
    /// <param name="values">The supplied replacement creation data.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The actual predecessor and generated replacement reference.</returns>
    public Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>> ReplaceWithNewAsync(
        EdgeInput<TNodeKey> replacement,
        TData values,
        CancellationToken cancellationToken
    )
    {
        new GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>(_edge.Binding).RequireNamed();

        return ExchangeAsync(default, replacement, values, cancellationToken);
    }

    internal Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExchangeAsync(
        GraphValue<TEdgeKey> key,
        EdgeInput<TNodeKey> replacement,
        TData values,
        CancellationToken cancellationToken
    ) => _edge
        .Binding
        .ResolveExecutor()
        .ExecuteExchangeAsync(
            new GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey>(_edge.CreateRemoveRequest(), key, replacement),
            _mapping,
            values,
            cancellationToken);
}
