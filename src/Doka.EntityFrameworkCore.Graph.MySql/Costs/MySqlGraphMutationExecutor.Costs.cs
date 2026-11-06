namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor
{
    protected override GraphSupport QualifyCostChangeCore() => GraphSupport.Supported;

    protected override Task<GraphChangeReceipt> ExecuteCostChangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TCost>(
        GraphCostChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        CancellationToken cancellationToken
    ) => MySqlGraphEdgeWriter.ChangeCostAsync(request, cancellationToken);
}
