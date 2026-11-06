namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor
{
    protected override Task<GraphChangeReceipt> ExecuteDataChangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    ) => MySqlGraphEdgeWriter.ChangeDataAsync(request, cancellationToken);
}
