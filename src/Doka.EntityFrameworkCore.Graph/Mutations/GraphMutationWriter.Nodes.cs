namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Addresses one local node without inferring reference provenance.</summary>
    /// <param name="key">The complete mapped node key.</param>
    /// <returns>An immutable node mutation description.</returns>
    public GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey> Node(
        TNodeKey key
    )
    {
        Binding.Validate();
        ArgumentNullException.ThrowIfNull(key);

        return new GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey>(Binding, key, default);
    }

    /// <summary>Addresses a node while retaining its complete reference for terminal validation.</summary>
    /// <param name="reference">A node from this complete graph, store and instance.</param>
    /// <returns>An immutable node mutation description.</returns>
    public GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey> Node(
        NodeReference<TGraphKey, TNodeKey> reference
    )
    {
        Binding.Validate();
        reference.EnsureValid();
        var operand = GraphValue.Specified<NodeReference<TGraphKey, TNodeKey>>(reference);
        Binding.RequireDomainCompatible(operand);

        return new GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey>(Binding, reference.Key, operand);
    }

    /// <summary>Ensures an isolated participation node without requiring a complete Host entity.</summary>
    /// <param name="key">The complete mapped node key.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual added or already-present node.</returns>
    public Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> AddNodeAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    ) => Node(key)
        .EnsureAsync(cancellationToken);

    /// <summary>Ensures an isolated participation node with an explicitly supplied typed data claim.</summary>
    /// <typeparam name="TData">The declared input shape, including nullable scalar forms.</typeparam>
    /// <param name="key">The complete mapped node key.</param>
    /// <param name="mapping">The existing named node data role.</param>
    /// <param name="values">The explicitly supplied values; null and defaults remain supplied.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual added or matching already-present node.</returns>
    public Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> AddNodeAsync<TData>(
        TNodeKey key,
        GraphData<TData> mapping,
        TData values,
        CancellationToken cancellationToken
    ) => Node(key)
        .WithData(mapping)
        .EnsureAsync(values, cancellationToken);
}
