namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor
{
    protected override GraphSupport InspectBulkCore<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references
    ) => MySqlGraphEdgeWriter.InspectBulk(request, references);

    protected override Task<GraphAddBatchReceipt>
        ExecuteBulkCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
            Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
                CancellationToken, Task>? consume,
            CancellationToken cancellationToken
        ) => MySqlGraphEdgeWriter.BulkAsync(request, consume, cancellationToken);
}
