namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Atomically replaces this relationship with an explicitly named independent edge.</summary>
    /// <param name="newKey">The explicit replacement edge key.</param>
    /// <param name="replacement">The explicit replacement structure.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The actual predecessor and resulting replacement reference.</returns>
    public Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>> ReplaceWithNamedAsync(
        TEdgeKey newKey,
        EdgeInput<TNodeKey> replacement,
        CancellationToken cancellationToken
    )
    {
        new GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>(Binding).RequireNamed();

        return ExchangeAsync(GraphValue.Specified(newKey), replacement, cancellationToken);
    }

    /// <summary>Atomically replaces this relationship with a newly generated independent edge.</summary>
    /// <param name="replacement">The explicit replacement structure.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The actual predecessor and generated replacement reference.</returns>
    public Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>> ReplaceWithNewAsync(
        EdgeInput<TNodeKey> replacement,
        CancellationToken cancellationToken
    )
    {
        new GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>(Binding).RequireNamed();

        return ExchangeAsync(default, replacement, cancellationToken);
    }

    internal Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExchangeAsync(
        GraphValue<TEdgeKey> key,
        EdgeInput<TNodeKey> replacement,
        CancellationToken cancellationToken
    ) => Binding
        .ResolveExecutor()
        .ExecuteExchangeAsync(
            new GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey>(CreateRemoveRequest(), key, replacement),
            cancellationToken);
}
