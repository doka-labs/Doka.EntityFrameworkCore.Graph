namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Describes one atomic finite named addition source.</summary>
    /// <param name="source">The finite IEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphAddBatchReceipt> AddNamedEdges(
        IEnumerable<NamedEdgeInput<TNodeKey, TEdgeKey>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, NamedEdgeInput<TNodeKey, TEdgeKey>, GraphNoData, int>(
                Binding,
                source,
                null,
                null,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, GraphNoData, int>(
                    GraphValue.Specified(row.Key),
                    row.Structure,
                    default,
                    0),
                null,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Describes one atomic finite named addition source.</summary>
    /// <param name="source">The finite IAsyncEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphAddBatchReceipt> AddNamedEdges(
        IAsyncEnumerable<NamedEdgeInput<TNodeKey, TEdgeKey>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, NamedEdgeInput<TNodeKey, TEdgeKey>, GraphNoData, int>(
                Binding,
                null,
                source,
                null,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, GraphNoData, int>(
                    GraphValue.Specified(row.Key),
                    row.Structure,
                    default,
                    0),
                null,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Describes one atomic finite named addition source.</summary>
    /// <param name="source">The finite IQueryable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphAddBatchReceipt> AddNamedEdgesFrom(
        IQueryable<NamedEdgeInput<TNodeKey, TEdgeKey>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, NamedEdgeInput<TNodeKey, TEdgeKey>, GraphNoData, int>(
                Binding,
                null,
                null,
                source,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, GraphNoData, int>(
                    GraphValue.Specified(row.Key),
                    row.Structure,
                    default,
                    0),
                null,
                true);

        return GraphBulkOperations.Named(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <param name="source">The finite IEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphCreateBatchReceipt> CreateEdges(
        IEnumerable<EdgeInput<TNodeKey>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireNamed();
        var request = new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, EdgeInput<TNodeKey>, GraphNoData, int>(
            Binding,
            source,
            null,
            null,
            row => new GraphBulkInput<TNodeKey, TEdgeKey, GraphNoData, int>(default, row, default, 0),
            null,
            false);

        return GraphBulkOperations.Create(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <param name="source">The finite IAsyncEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphCreateBatchReceipt> CreateEdges(
        IAsyncEnumerable<EdgeInput<TNodeKey>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireNamed();
        var request = new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, EdgeInput<TNodeKey>, GraphNoData, int>(
            Binding,
            null,
            source,
            null,
            row => new GraphBulkInput<TNodeKey, TEdgeKey, GraphNoData, int>(default, row, default, 0),
            null,
            false);

        return GraphBulkOperations.Create(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <param name="source">The finite IQueryable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphBulkMutation<GraphCreateBatchReceipt> CreateEdgesFrom(
        IQueryable<EdgeInput<TNodeKey>> source
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireNamed();
        var request = new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, EdgeInput<TNodeKey>, GraphNoData, int>(
            Binding,
            null,
            null,
            source,
            row => new GraphBulkInput<TNodeKey, TEdgeKey, GraphNoData, int>(default, row, default, 0),
            null,
            false);

        return GraphBulkOperations.Create(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <typeparam name="TCorrelation">The exact caller correlation type.</typeparam>
    /// <param name="source">The finite IEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphCreatedEdgesOperation<TGraphKey, TNodeKey, TEdgeKey, TCorrelation> CreateCorrelatedEdges<TCorrelation>(
        IEnumerable<CorrelatedEdgeInput<EdgeInput<TNodeKey>, TCorrelation>> source
    )
        where TCorrelation : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, CorrelatedEdgeInput<EdgeInput<TNodeKey>, TCorrelation>,
                GraphNoData, TCorrelation>(
                Binding,
                source,
                null,
                null,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, GraphNoData, TCorrelation>(
                    default,
                    row.Input,
                    default,
                    row.Correlation),
                null,
                false);

        return GraphBulkOperations.Created(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <typeparam name="TCorrelation">The exact caller correlation type.</typeparam>
    /// <param name="source">The finite IAsyncEnumerable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphCreatedEdgesOperation<TGraphKey, TNodeKey, TEdgeKey, TCorrelation> CreateCorrelatedEdges<TCorrelation>(
        IAsyncEnumerable<CorrelatedEdgeInput<EdgeInput<TNodeKey>, TCorrelation>> source
    )
        where TCorrelation : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, CorrelatedEdgeInput<EdgeInput<TNodeKey>, TCorrelation>,
                GraphNoData, TCorrelation>(
                Binding,
                null,
                source,
                null,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, GraphNoData, TCorrelation>(
                    default,
                    row.Input,
                    default,
                    row.Correlation),
                null,
                false);

        return GraphBulkOperations.Created(request);
    }

    /// <summary>Describes one atomic finite independent creation source.</summary>
    /// <typeparam name="TCorrelation">The exact caller correlation type.</typeparam>
    /// <param name="source">The finite IQueryable input, enumerated once per attempt.</param>
    /// <returns>An immutable operation retaining the actual source contract.</returns>
    public GraphCreatedEdgesOperation<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>
        CreateCorrelatedEdgesFrom<TCorrelation>(
            IQueryable<CorrelatedEdgeInput<EdgeInput<TNodeKey>, TCorrelation>> source
        )
        where TCorrelation : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        RequireNamed();
        var request =
            new GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, CorrelatedEdgeInput<EdgeInput<TNodeKey>, TCorrelation>,
                GraphNoData, TCorrelation>(
                Binding,
                null,
                null,
                source,
                row => new GraphBulkInput<TNodeKey, TEdgeKey, GraphNoData, TCorrelation>(
                    default,
                    row.Input,
                    default,
                    row.Correlation),
                null,
                false);

        return GraphBulkOperations.Created(request);
    }
}
