namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor
{
    internal override Task<GraphRemoveBatchReceipt> ExecuteSelectionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> selection,
        CancellationToken cancellationToken
    ) => MySqlGraphEdgeWriter.RemoveSelectionAsync(selection, cancellationToken);
}
