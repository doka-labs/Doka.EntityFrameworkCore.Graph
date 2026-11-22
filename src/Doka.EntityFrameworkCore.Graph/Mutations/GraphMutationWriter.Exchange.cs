namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports one atomic relationship replacement and its actual before and after identities.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete edge key.</typeparam>
/// <param name="Outcome">Whether the relationship changed.</param>
/// <param name="ReplacementOutcome">Whether the replacement original was inserted.</param>
/// <param name="Previous">The actual addressed predecessor.</param>
/// <param name="Current">The actual replacement.</param>
[PublicAPI]
public sealed record GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>(
    GraphChangeOutcome Outcome,
    GraphAddOutcome ReplacementOutcome,
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Previous,
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Current
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;

internal sealed record GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> Previous,
    GraphValue<TEdgeKey> ReplacementKey,
    EdgeInput<TNodeKey> Structure
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;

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

        return ExchangeAsync(GraphValue.Specified<TEdgeKey>(newKey), replacement, cancellationToken);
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

        return ExchangeAsync(GraphValue.Specified<TEdgeKey>(newKey), replacement, values, cancellationToken);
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
