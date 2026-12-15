namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphEdgeDataWriter<TGraphKey, TNodeKey, TEdgeKey, TData>
{
    /// <summary>Describes one atomic finite named addition source.</summary>
    /// <param name="source">The finite IEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphAddBatchReceipt> AddNamedEdges(
        IEnumerable<GraphDataInput<NamedEdgeInput<TNodeKey, TEdgeKey>, TData>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        _writer.RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey,
                GraphDataInput<NamedEdgeInput<TNodeKey, TEdgeKey>, TData>, TData, int>(
                Binding,
                source,
                null,
                null,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, TData, int>(
                    GraphValue.Specified(row.Input.Key),
                    row.Input.Structure,
                    row.Data,
                    0),
                Mapping,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Describes one atomic finite named addition source.</summary>
    /// <param name="source">The finite IAsyncEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphAddBatchReceipt> AddNamedEdges(
        IAsyncEnumerable<GraphDataInput<NamedEdgeInput<TNodeKey, TEdgeKey>, TData>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        _writer.RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey,
                GraphDataInput<NamedEdgeInput<TNodeKey, TEdgeKey>, TData>, TData, int>(
                Binding,
                null,
                source,
                null,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, TData, int>(
                    GraphValue.Specified(row.Input.Key),
                    row.Input.Structure,
                    row.Data,
                    0),
                Mapping,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Describes one atomic finite named addition source.</summary>
    /// <param name="source">The finite IQueryable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphAddBatchReceipt> AddNamedEdgesFrom(
        IQueryable<GraphDataInput<NamedEdgeInput<TNodeKey, TEdgeKey>, TData>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        _writer.RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey,
                GraphDataInput<NamedEdgeInput<TNodeKey, TEdgeKey>, TData>, TData, int>(
                Binding,
                null,
                null,
                source,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, TData, int>(
                    GraphValue.Specified(row.Input.Key),
                    row.Input.Structure,
                    row.Data,
                    0),
                Mapping,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <param name="source">The finite IEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphCreateBatchReceipt> CreateEdges(
        IEnumerable<GraphDataInput<EdgeInput<TNodeKey>, TData>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        _writer.RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, GraphDataInput<EdgeInput<TNodeKey>, TData>, TData, int>(
                Binding,
                source,
                null,
                null,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, TData, int>(default, row.Input, row.Data, 0),
                Mapping,
                false);

        return GraphBulkOperations.Create(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <param name="source">The finite IAsyncEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphCreateBatchReceipt> CreateEdges(
        IAsyncEnumerable<GraphDataInput<EdgeInput<TNodeKey>, TData>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        _writer.RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, GraphDataInput<EdgeInput<TNodeKey>, TData>, TData, int>(
                Binding,
                null,
                source,
                null,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, TData, int>(default, row.Input, row.Data, 0),
                Mapping,
                false);

        return GraphBulkOperations.Create(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <param name="source">The finite IQueryable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphCreateBatchReceipt> CreateEdgesFrom(
        IQueryable<GraphDataInput<EdgeInput<TNodeKey>, TData>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        _writer.RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, GraphDataInput<EdgeInput<TNodeKey>, TData>, TData, int>(
                Binding,
                null,
                null,
                source,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, TData, int>(default, row.Input, row.Data, 0),
                Mapping,
                false);

        return GraphBulkOperations.Create(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <typeparam name="TCorrelation">The exact caller correlation type.</typeparam>
    /// <param name="source">The finite IEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphCreatedEdgesOperation<TGraphKey, TNodeKey, TEdgeKey, TCorrelation> CreateCorrelatedEdges<TCorrelation>(
        IEnumerable<CorrelatedEdgeInput<GraphDataInput<EdgeInput<TNodeKey>, TData>, TCorrelation>> source
    )
        where TCorrelation : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        _writer.RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey,
                CorrelatedEdgeInput<GraphDataInput<EdgeInput<TNodeKey>, TData>, TCorrelation>, TData, TCorrelation>(
                Binding,
                source,
                null,
                null,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, TData, TCorrelation>(
                    default,
                    row.Input.Input,
                    row.Input.Data,
                    row.Correlation),
                Mapping,
                false);

        return GraphBulkOperations.Created(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <typeparam name="TCorrelation">The exact caller correlation type.</typeparam>
    /// <param name="source">The finite IAsyncEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphCreatedEdgesOperation<TGraphKey, TNodeKey, TEdgeKey, TCorrelation> CreateCorrelatedEdges<TCorrelation>(
        IAsyncEnumerable<CorrelatedEdgeInput<GraphDataInput<EdgeInput<TNodeKey>, TData>, TCorrelation>> source
    )
        where TCorrelation : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        _writer.RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey,
                CorrelatedEdgeInput<GraphDataInput<EdgeInput<TNodeKey>, TData>, TCorrelation>, TData, TCorrelation>(
                Binding,
                null,
                source,
                null,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, TData, TCorrelation>(
                    default,
                    row.Input.Input,
                    row.Input.Data,
                    row.Correlation),
                Mapping,
                false);

        return GraphBulkOperations.Created(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <typeparam name="TCorrelation">The exact caller correlation type.</typeparam>
    /// <param name="source">The finite IQueryable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphCreatedEdgesOperation<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>
        CreateCorrelatedEdgesFrom<TCorrelation>(
            IQueryable<CorrelatedEdgeInput<GraphDataInput<EdgeInput<TNodeKey>, TData>, TCorrelation>> source
        )
        where TCorrelation : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        _writer.RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey,
                CorrelatedEdgeInput<GraphDataInput<EdgeInput<TNodeKey>, TData>, TCorrelation>, TData, TCorrelation>(
                Binding,
                null,
                null,
                source,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, TData, TCorrelation>(
                    default,
                    row.Input.Input,
                    row.Input.Data,
                    row.Correlation),
                Mapping,
                false);

        return GraphBulkOperations.Created(request);
    }
}
