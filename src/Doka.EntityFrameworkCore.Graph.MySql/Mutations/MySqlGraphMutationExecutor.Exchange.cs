namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor
{
    protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => MySqlGraphEdgeWriter.ExchangeAsync(request, null, cancellationToken);

    protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        ) => MySqlGraphEdgeWriter.ExchangeAsync(
        request,
        new GraphMutationValues.Input<TData>(mapping, values),
        cancellationToken);
}
