namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor
{
    protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => MySqlGraphEdgeWriter.CreateAsync(request, null, cancellationToken);

    protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        ) => MySqlGraphEdgeWriter.CreateAsync(
        request,
        new GraphMutationValues.Input<TData>(mapping, values),
        cancellationToken);
}
