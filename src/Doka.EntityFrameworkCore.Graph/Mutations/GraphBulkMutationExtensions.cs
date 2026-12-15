namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Provides simple-edge bulk and atomic replacement conveniences over the shared mutation owner.</summary>
[PublicAPI]
public static class GraphBulkMutationExtensions
{
    /// <summary>Describes atomic simple-edge addition from a finite typed source.</summary>
    /// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
    /// <typeparam name="TNodeKey">The node key.</typeparam>
    /// <param name="writer">The actual simple-edge writer.</param>
    /// <param name="source">The finite input source.</param>
    /// <returns>The shared atomic named-input operation.</returns>
    public static GraphBulkMutation<GraphAddBatchReceipt> AddEdges<TGraphKey, TNodeKey>(
        this GraphMutationWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> writer,
        IEnumerable<EdgeInput<TNodeKey>> source
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(source);
        writer.Binding.Validate();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>, EdgeInput<TNodeKey>, GraphNoData, int>(
                writer.Binding,
                source,
                null,
                null,
                row => new GraphBulkInput<TNodeKey, SimpleEdgeKey<TNodeKey>, GraphNoData, int>(
                    default,
                    row,
                    default,
                    0),
                null,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Describes atomic simple-edge addition from a finite typed source.</summary>
    /// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
    /// <typeparam name="TNodeKey">The node key.</typeparam>
    /// <param name="writer">The actual simple-edge writer.</param>
    /// <param name="source">The finite input source.</param>
    /// <returns>The shared atomic named-input operation.</returns>
    public static GraphBulkMutation<GraphAddBatchReceipt> AddEdges<TGraphKey, TNodeKey>(
        this GraphMutationWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> writer,
        IAsyncEnumerable<EdgeInput<TNodeKey>> source
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(source);
        writer.Binding.Validate();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>, EdgeInput<TNodeKey>, GraphNoData, int>(
                writer.Binding,
                null,
                source,
                null,
                row => new GraphBulkInput<TNodeKey, SimpleEdgeKey<TNodeKey>, GraphNoData, int>(
                    default,
                    row,
                    default,
                    0),
                null,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Describes atomic simple-edge addition from a finite typed source.</summary>
    /// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
    /// <typeparam name="TNodeKey">The node key.</typeparam>
    /// <param name="writer">The actual simple-edge writer.</param>
    /// <param name="source">The finite input source.</param>
    /// <returns>The shared atomic named-input operation.</returns>
    public static GraphBulkMutation<GraphAddBatchReceipt> AddEdgesFrom<TGraphKey, TNodeKey>(
        this GraphMutationWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> writer,
        IQueryable<EdgeInput<TNodeKey>> source
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(source);
        writer.Binding.Validate();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>, EdgeInput<TNodeKey>, GraphNoData, int>(
                writer.Binding,
                null,
                null,
                source,
                row => new GraphBulkInput<TNodeKey, SimpleEdgeKey<TNodeKey>, GraphNoData, int>(
                    default,
                    row,
                    default,
                    0),
                null,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Atomically replaces a simple relationship using its complete structural identity.</summary>
    /// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
    /// <typeparam name="TNodeKey">The node key.</typeparam>
    /// <param name="edge">The addressed simple relationship.</param>
    /// <param name="replacement">The complete replacement structure.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual before and after references.</returns>
    public static Task<GraphExchangeReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>> ReplaceWithAsync<TGraphKey,
        TNodeKey>(
        this GraphEdgeMutation<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> edge,
        EdgeInput<TNodeKey> replacement,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(edge);
        var kind = edge.Binding.ResolveKind(replacement);
        var key = new SimpleEdgeKey<TNodeKey>(replacement.Source, replacement.Target, kind);

        return edge.ExchangeAsync(GraphValue.Specified(key), replacement, cancellationToken);
    }

    /// <summary>Describes atomic simple-edge addition from a finite typed source.</summary>
    /// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
    /// <typeparam name="TNodeKey">The node key.</typeparam>
    /// <typeparam name="TData">The mapped creation data.</typeparam>
    /// <param name="writer">The actual simple-edge writer.</param>
    /// <param name="source">The finite input source.</param>
    /// <returns>The shared atomic named-input operation.</returns>
    public static GraphBulkMutation<GraphAddBatchReceipt> AddEdges<TGraphKey, TNodeKey, TData>(
        this GraphEdgeDataWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>, TData> writer,
        IEnumerable<GraphDataInput<EdgeInput<TNodeKey>, TData>> source
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(source);
        writer.Binding.Validate();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>,
                GraphDataInput<EdgeInput<TNodeKey>, TData>, TData, int>(
                writer.Binding,
                source,
                null,
                null,
                row => new GraphBulkInput<TNodeKey, SimpleEdgeKey<TNodeKey>, TData, int>(
                    default,
                    row.Input,
                    row.Data,
                    0),
                writer.Mapping,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Describes atomic simple-edge addition from a finite typed source.</summary>
    /// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
    /// <typeparam name="TNodeKey">The node key.</typeparam>
    /// <typeparam name="TData">The mapped creation data.</typeparam>
    /// <param name="writer">The actual simple-edge writer.</param>
    /// <param name="source">The finite input source.</param>
    /// <returns>The shared atomic named-input operation.</returns>
    public static GraphBulkMutation<GraphAddBatchReceipt> AddEdges<TGraphKey, TNodeKey, TData>(
        this GraphEdgeDataWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>, TData> writer,
        IAsyncEnumerable<GraphDataInput<EdgeInput<TNodeKey>, TData>> source
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(source);
        writer.Binding.Validate();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>,
                GraphDataInput<EdgeInput<TNodeKey>, TData>, TData, int>(
                writer.Binding,
                null,
                source,
                null,
                row => new GraphBulkInput<TNodeKey, SimpleEdgeKey<TNodeKey>, TData, int>(
                    default,
                    row.Input,
                    row.Data,
                    0),
                writer.Mapping,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Describes atomic simple-edge addition from a finite typed source.</summary>
    /// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
    /// <typeparam name="TNodeKey">The node key.</typeparam>
    /// <typeparam name="TData">The mapped creation data.</typeparam>
    /// <param name="writer">The actual simple-edge writer.</param>
    /// <param name="source">The finite input source.</param>
    /// <returns>The shared atomic named-input operation.</returns>
    public static GraphBulkMutation<GraphAddBatchReceipt> AddEdgesFrom<TGraphKey, TNodeKey, TData>(
        this GraphEdgeDataWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>, TData> writer,
        IQueryable<GraphDataInput<EdgeInput<TNodeKey>, TData>> source
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(source);
        writer.Binding.Validate();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>,
                GraphDataInput<EdgeInput<TNodeKey>, TData>, TData, int>(
                writer.Binding,
                null,
                null,
                source,
                row => new GraphBulkInput<TNodeKey, SimpleEdgeKey<TNodeKey>, TData, int>(
                    default,
                    row.Input,
                    row.Data,
                    0),
                writer.Mapping,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Atomically replaces a simple relationship using its complete structural identity.</summary>
    /// <typeparam name="TGraphKey">The graph-instance key.</typeparam>
    /// <typeparam name="TNodeKey">The node key.</typeparam>
    /// <typeparam name="TData">The replacement creation data.</typeparam>
    /// <param name="edge">The addressed simple relationship.</param>
    /// <param name="replacement">The complete replacement structure.</param>
    /// <param name="values">The supplied creation data.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual before and after references.</returns>
    public static Task<GraphExchangeReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>> ReplaceWithAsync<TGraphKey,
        TNodeKey, TData>(
        this GraphEdgeDataMutation<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>, TData> edge,
        EdgeInput<TNodeKey> replacement,
        TData values,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(edge);
        var kind = edge.EdgeBinding.ResolveKind(replacement);
        var key = new SimpleEdgeKey<TNodeKey>(replacement.Source, replacement.Target, kind);

        return edge.ExchangeAsync(GraphValue.Specified(key), replacement, values, cancellationToken);
    }
}
